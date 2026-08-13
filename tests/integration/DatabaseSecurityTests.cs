using Npgsql;
using NpgsqlTypes;

namespace NkPlatform.ControlApi.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class DatabaseSecurityTests(PostgresFixture database)
{
    [Fact]
    public async Task Runtime_logins_have_only_their_expected_role_and_no_elevated_attributes()
    {
        await AssertLeastPrivilegeAsync(database.ApplicationConnectionString, "nk_app");
        await AssertLeastPrivilegeAsync(database.PlatformConnectionString, "nk_platform_app");
        await AssertLeastPrivilegeAsync(database.AuditConnectionString, "nk_audit_writer");
    }

    [Fact]
    public async Task Runtime_logins_cannot_assume_another_runtime_role()
    {
        var cases = new[]
        {
            (database.ApplicationConnectionString, Forbidden: new[] { "nk_platform_app", "nk_audit_writer" }),
            (database.PlatformConnectionString, Forbidden: new[] { "nk_app", "nk_audit_writer" }),
            (database.AuditConnectionString, Forbidden: new[] { "nk_app", "nk_platform_app" })
        };

        foreach (var (connectionString, forbiddenRoles) in cases)
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync();
            foreach (var forbiddenRole in forbiddenRoles)
            {
                await using var command = new NpgsqlCommand($"SET ROLE {forbiddenRole}", connection);
                var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
                Assert.Equal("42501", error.SqlState);
            }
        }
    }

    [Fact]
    public void Api_startup_rejects_an_elevated_runtime_login()
    {
        using var factory = new NkApiFactory(
            database.DatabaseConnectionString,
            database.PlatformConnectionString,
            database.AuditConnectionString,
            database.ContextCapability);

        Assert.ThrowsAny<Exception>(() => factory.CreateClient());
    }

    [Fact]
    public async Task Missing_tenant_context_denies_rows()
    {
        await using var connection = await OpenApplicationConnectionAsync("northstar-admin", tenantId: null);
        await using var command = new NpgsqlCommand("SELECT count(*) FROM nk.sites", connection.Connection, connection.Transaction);
        Assert.Equal(0L, await command.ExecuteScalarAsync());
    }

    [Fact]
    public async Task Rls_prevents_direct_cross_tenant_query()
    {
        var brightwell = await database.CustomerIdAsync("brightwell");
        await using var connection = await OpenApplicationConnectionAsync("northstar-admin", brightwell);
        await using var command = new NpgsqlCommand("SELECT count(*) FROM nk.sites WHERE tenant_id = @tenant_id", connection.Connection, connection.Transaction);
        command.Parameters.AddWithValue("tenant_id", brightwell);
        Assert.Equal(0L, await command.ExecuteScalarAsync());

        await using var substitutedSubject = new NpgsqlCommand(
            "SELECT count(*) FROM nk.accessible_customers('harbour-admin')",
            connection.Connection,
            connection.Transaction);
        Assert.Equal(0L, await substitutedSubject.ExecuteScalarAsync());

        await using var substitutedPlatformAdministrator = new NpgsqlCommand(
            "SELECT nk.is_platform_administrator('platform-admin')",
            connection.Connection,
            connection.Transaction);
        Assert.False((bool)(await substitutedPlatformAdministrator.ExecuteScalarAsync() ?? true));
    }

    [Fact]
    public async Task Runtime_database_credential_cannot_forge_context_with_custom_gucs_or_wrong_capability()
    {
        var alder = await database.CustomerIdAsync("alder-finch");
        await using (var connection = new NpgsqlConnection(database.ApplicationConnectionString))
        {
            await connection.OpenAsync();
            await using var transaction = await connection.BeginTransactionAsync();
            await using (var role = new NpgsqlCommand("SET LOCAL ROLE nk_app", connection, transaction))
            {
                await role.ExecuteNonQueryAsync();
            }

            await using (var forgedGuc = new NpgsqlCommand("""
                SELECT set_config('nk.subject', 'alder-admin', true),
                       set_config('nk.tenant_id', @tenant_id, true)
                """, connection, transaction))
            {
                forgedGuc.Parameters.AddWithValue("tenant_id", alder.ToString());
                await forgedGuc.ExecuteNonQueryAsync();
            }

            await using var read = new NpgsqlCommand(
                "SELECT count(*) FROM nk.sites WHERE tenant_id = @tenant_id",
                connection,
                transaction);
            read.Parameters.AddWithValue("tenant_id", alder);
            Assert.Equal(0L, await read.ExecuteScalarAsync());
        }

        await using (var connection = new NpgsqlConnection(database.ApplicationConnectionString))
        {
            await connection.OpenAsync();
            await using var transaction = await connection.BeginTransactionAsync();
            await using (var role = new NpgsqlCommand("SET LOCAL ROLE nk_app", connection, transaction))
            {
                await role.ExecuteNonQueryAsync();
            }

            await using var establish = new NpgsqlCommand(
                "SELECT nk.establish_request_context(@capability, 'alder-admin', @tenant_id, NULL, '')",
                connection,
                transaction);
            establish.Parameters.AddWithValue("capability", $"wrong-context-{Guid.NewGuid():N}");
            establish.Parameters.AddWithValue("tenant_id", alder);
            var error = await Assert.ThrowsAsync<PostgresException>(() => establish.ExecuteNonQueryAsync());
            Assert.Equal("42501", error.SqlState);
        }
    }

    [Fact]
    public async Task Ordinary_application_role_cannot_update_or_delete_audit_events()
    {
        var alder = await database.CustomerIdAsync("alder-finch");
        await using var connection = await OpenApplicationConnectionAsync("alder-admin", alder);

        await using var update = new NpgsqlCommand("UPDATE nk.audit_events SET action = 'tampered' WHERE tenant_id = @tenant_id", connection.Connection, connection.Transaction);
        update.Parameters.AddWithValue("tenant_id", alder);
        var updateError = await Assert.ThrowsAsync<PostgresException>(() => update.ExecuteNonQueryAsync());
        Assert.Equal("42501", updateError.SqlState);

        await connection.Transaction.RollbackAsync();
        await using var second = await OpenApplicationConnectionAsync("alder-admin", alder);
        await using var delete = new NpgsqlCommand("DELETE FROM nk.audit_events WHERE tenant_id = @tenant_id", second.Connection, second.Transaction);
        delete.Parameters.AddWithValue("tenant_id", alder);
        var deleteError = await Assert.ThrowsAsync<PostgresException>(() => delete.ExecuteNonQueryAsync());
        Assert.Equal("42501", deleteError.SqlState);

        await second.Transaction.RollbackAsync();
        await using var third = await OpenApplicationConnectionAsync("alder-admin", alder);
        await using var truncate = new NpgsqlCommand("TRUNCATE TABLE nk.audit_events", third.Connection, third.Transaction);
        var truncateError = await Assert.ThrowsAsync<PostgresException>(() => truncate.ExecuteNonQueryAsync());
        Assert.Equal("42501", truncateError.SqlState);
    }

    [Fact]
    public async Task Platform_and_audit_runtime_roles_cannot_truncate_audit_evidence()
    {
        foreach (var (connectionString, role) in new[]
        {
            (database.PlatformConnectionString, "nk_platform_app"),
            (database.AuditConnectionString, "nk_audit_writer")
        })
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync();
            await using var transaction = await connection.BeginTransactionAsync();
            await SetRoleAsync(connection, transaction, role);
            await using var truncate = new NpgsqlCommand("TRUNCATE TABLE nk.audit_events", connection, transaction);
            var error = await Assert.ThrowsAsync<PostgresException>(() => truncate.ExecuteNonQueryAsync());
            Assert.Equal("42501", error.SqlState);
        }
    }

    [Fact]
    public async Task Runtime_logins_cannot_mutate_migration_history_or_access_context_capability_storage()
    {
        foreach (var sql in new[]
        {
            "UPDATE nk.schema_migrations SET version = version",
            "DELETE FROM nk.schema_migrations",
            "TRUNCATE TABLE nk.schema_migrations",
            "SELECT * FROM nk.request_context_credentials",
            "UPDATE nk.request_context_credentials SET secret_digest = secret_digest"
        })
        {
            await using var connection = await OpenApplicationConnectionAsync("alder-admin", tenantId: null);
            await using var command = new NpgsqlCommand(sql, connection.Connection, connection.Transaction);
            var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
            Assert.Equal("42501", error.SqlState);
        }
    }

    [Fact]
    public async Task Api_startup_rejects_recursive_unexpected_set_role_membership()
    {
        var unexpectedRole = $"nk_t_unexpected_{Guid.NewGuid():N}";
        var quotedRole = new NpgsqlCommandBuilder().QuoteIdentifier(unexpectedRole);
        await ExecuteAdminAsync($"CREATE ROLE {quotedRole} NOLOGIN BYPASSRLS; GRANT {quotedRole} TO nk_app;");
        try
        {
            using var factory = CreateFactory();
            Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        }
        finally
        {
            await ExecuteAdminAsync($"REVOKE {quotedRole} FROM nk_app; DROP ROLE {quotedRole};");
        }
    }

    [Fact]
    public async Task Api_startup_rejects_admin_option_on_expected_membership()
    {
        var login = new NpgsqlConnectionStringBuilder(database.ApplicationConnectionString).Username!;
        var quotedLogin = new NpgsqlCommandBuilder().QuoteIdentifier(login);
        await ExecuteAdminAsync($"GRANT nk_app TO {quotedLogin} WITH ADMIN OPTION;");
        try
        {
            using var factory = CreateFactory();
            Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        }
        finally
        {
            await ExecuteAdminAsync($"REVOKE ADMIN OPTION FOR nk_app FROM {quotedLogin};");
        }
    }

    [Fact]
    public async Task Api_startup_rejects_runtime_login_object_ownership()
    {
        var login = new NpgsqlConnectionStringBuilder(database.ApplicationConnectionString).Username!;
        var quotedLogin = new NpgsqlCommandBuilder().QuoteIdentifier(login);
        var tableName = $"privilege_validation_{Guid.NewGuid():N}";
        var quotedTable = new NpgsqlCommandBuilder().QuoteIdentifier(tableName);
        var migrationLogin = new NpgsqlConnectionStringBuilder(database.DatabaseConnectionString).Username!;
        var quotedMigrationLogin = new NpgsqlCommandBuilder().QuoteIdentifier(migrationLogin);
        await ExecuteAdminAsync($"CREATE TABLE nk.{quotedTable} (id integer); ALTER TABLE nk.{quotedTable} OWNER TO {quotedLogin};");
        try
        {
            using var factory = CreateFactory();
            Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        }
        finally
        {
            await ExecuteAdminAsync($"ALTER TABLE nk.{quotedTable} OWNER TO {quotedMigrationLogin}; DROP TABLE nk.{quotedTable};");
        }
    }

    [Fact]
    public async Task Api_startup_rejects_direct_schema_create_authority()
    {
        var login = new NpgsqlConnectionStringBuilder(database.ApplicationConnectionString).Username!;
        var quotedLogin = new NpgsqlCommandBuilder().QuoteIdentifier(login);
        await ExecuteAdminAsync($"GRANT CREATE ON SCHEMA nk TO {quotedLogin};");
        try
        {
            using var factory = CreateFactory();
            Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        }
        finally
        {
            await ExecuteAdminAsync($"REVOKE CREATE ON SCHEMA nk FROM {quotedLogin};");
        }
    }

    [Fact]
    public async Task Pooled_connections_do_not_retain_subject_tenant_platform_or_correlation_context()
    {
        var alder = await database.CustomerIdAsync("alder-finch");
        var brightwell = await database.CustomerIdAsync("brightwell");
        var builder = new NpgsqlConnectionStringBuilder(database.ApplicationConnectionString)
        {
            Pooling = true,
            MinPoolSize = 0,
            MaxPoolSize = 1
        };
        await using var dataSource = NpgsqlDataSource.Create(builder.ConnectionString);

        for (var index = 0; index < 20; index++)
        {
            var subject = index % 2 == 0 ? "alder-admin" : "harbour-admin";
            var tenantId = index % 2 == 0 ? alder : brightwell;
            var correlationId = $"pool-context-{index}-{Guid.NewGuid():N}";
            await using (var connection = await dataSource.OpenConnectionAsync())
            await using (var transaction = await connection.BeginTransactionAsync())
            {
                await SetRoleAsync(connection, transaction, "nk_app");
                await AssertNoContextAsync(connection, transaction);
                await EstablishContextAsync(connection, transaction, subject, tenantId, correlationId);
                await using var inspect = new NpgsqlCommand(
                    "SELECT nk.current_subject(), nk.current_tenant_id(), nk.current_provider_id(), nk.current_correlation_id(), nk.is_platform_path(current_user, 'platform-admin')",
                    connection,
                    transaction);
                await using (var reader = await inspect.ExecuteReaderAsync())
                {
                    Assert.True(await reader.ReadAsync());
                    Assert.Equal(subject, reader.GetString(0));
                    Assert.Equal(tenantId, reader.GetGuid(1));
                    Assert.True(reader.IsDBNull(2));
                    Assert.Equal(correlationId, reader.GetString(3));
                    Assert.False(reader.GetBoolean(4));
                }
                await transaction.CommitAsync();
            }
        }

        await using var finalConnection = await dataSource.OpenConnectionAsync();
        await using var finalTransaction = await finalConnection.BeginTransactionAsync();
        await SetRoleAsync(finalConnection, finalTransaction, "nk_app");
        await AssertNoContextAsync(finalConnection, finalTransaction);
    }

    private async Task<TestDatabaseSession> OpenApplicationConnectionAsync(string subject, Guid? tenantId)
    {
        var connection = new NpgsqlConnection(database.ApplicationConnectionString);
        await connection.OpenAsync();
        var transaction = await connection.BeginTransactionAsync();
        await using (var role = new NpgsqlCommand("SET LOCAL ROLE nk_app", connection, transaction))
        {
            await role.ExecuteNonQueryAsync();
        }

        await using (var context = new NpgsqlCommand(
            "SELECT nk.establish_request_context(@capability, @subject, @tenant_id, NULL, '')",
            connection,
            transaction))
        {
            context.Parameters.AddWithValue("capability", database.ContextCapability);
            context.Parameters.AddWithValue("subject", subject);
            context.Parameters.Add(new NpgsqlParameter("tenant_id", NpgsqlDbType.Uuid)
            {
                Value = (object?)tenantId ?? DBNull.Value
            });
            await context.ExecuteNonQueryAsync();
        }

        return new TestDatabaseSession(connection, transaction);
    }

    private NkApiFactory CreateFactory() => new(
        database.ApplicationConnectionString,
        database.PlatformConnectionString,
        database.AuditConnectionString,
        database.ContextCapability);

    private async Task ExecuteAdminAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(database.DatabaseConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private async Task EstablishContextAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string subject,
        Guid tenantId,
        string correlationId)
    {
        await using var context = new NpgsqlCommand(
            "SELECT nk.establish_request_context(@capability, @subject, @tenant_id, NULL, @correlation_id)",
            connection,
            transaction);
        context.Parameters.AddWithValue("capability", database.ContextCapability);
        context.Parameters.AddWithValue("subject", subject);
        context.Parameters.AddWithValue("tenant_id", tenantId);
        context.Parameters.AddWithValue("correlation_id", correlationId);
        await context.ExecuteNonQueryAsync();
    }

    private static async Task SetRoleAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string role)
    {
        await using var roleCommand = new NpgsqlCommand($"SET LOCAL ROLE {role}", connection, transaction);
        await roleCommand.ExecuteNonQueryAsync();
    }

    private static async Task AssertNoContextAsync(NpgsqlConnection connection, NpgsqlTransaction transaction)
    {
        await using var command = new NpgsqlCommand(
            "SELECT nk.current_subject(), nk.current_tenant_id(), nk.current_provider_id(), nk.current_correlation_id(), nk.is_platform_administrator('platform-admin')",
            connection,
            transaction);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.True(reader.IsDBNull(0));
        Assert.True(reader.IsDBNull(1));
        Assert.True(reader.IsDBNull(2));
        Assert.True(reader.IsDBNull(3));
        Assert.False(reader.GetBoolean(4));
    }

    private static async Task AssertLeastPrivilegeAsync(string connectionString, string expectedRole)
    {
        const string sql = """
            SELECT login.rolsuper, login.rolcreatedb, login.rolcreaterole, login.rolinherit,
                   login.rolreplication, login.rolbypassrls,
                   COALESCE(array_agg(granted.rolname ORDER BY granted.rolname)
                       FILTER (WHERE granted.rolname IS NOT NULL), ARRAY[]::name[]),
                   COALESCE(bool_or(memberships.admin_option)
                       FILTER (WHERE granted.rolname IS NOT NULL), false),
                   COALESCE(bool_or(memberships.inherit_option)
                       FILTER (WHERE granted.rolname IS NOT NULL), false),
                   COALESCE(bool_or(memberships.set_option)
                       FILTER (WHERE granted.rolname IS NOT NULL), false)
            FROM pg_catalog.pg_roles login
            LEFT JOIN pg_catalog.pg_auth_members memberships ON memberships.member = login.oid
            LEFT JOIN pg_catalog.pg_roles granted ON granted.oid = memberships.roleid
            WHERE login.rolname = current_user
            GROUP BY login.rolname, login.rolsuper, login.rolcreatedb, login.rolcreaterole,
                     login.rolinherit, login.rolreplication, login.rolbypassrls
            """;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        for (var index = 0; index < 6; index++)
        {
            Assert.False(reader.GetBoolean(index));
        }

        Assert.Equal([expectedRole], reader.GetFieldValue<string[]>(6));
        Assert.False(reader.GetBoolean(7));
        Assert.False(reader.GetBoolean(8));
        Assert.True(reader.GetBoolean(9));
    }

    private sealed class TestDatabaseSession(NpgsqlConnection connection, NpgsqlTransaction transaction) : IAsyncDisposable
    {
        public NpgsqlConnection Connection { get; } = connection;
        public NpgsqlTransaction Transaction { get; } = transaction;

        public async ValueTask DisposeAsync()
        {
            await Transaction.DisposeAsync();
            await Connection.DisposeAsync();
        }
    }
}
