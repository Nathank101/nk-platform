using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using NkPlatform.ControlApi.Api;
using NkPlatform.ControlApi.Configuration;
using NkPlatform.ControlApi.Data;
using Npgsql;

namespace NkPlatform.ControlApi.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class MigrationCompatibilityTests(PostgresFixture database)
{
    [Fact]
    public async Task Fresh_database_contains_migrations_001_through_008()
    {
        await using var connection = new NpgsqlConnection(database.DatabaseConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT version FROM nk.schema_migrations ORDER BY version",
            connection);
        await using var reader = await command.ExecuteReaderAsync();
        var versions = new List<string>();
        while (await reader.ReadAsync())
        {
            versions.Add(reader.GetString(0));
        }

        Assert.Equal([
            "001_stage1_foundation",
            "002_audit_function_hardening",
            "003_subject_context_hardening",
            "004_idempotency_request_binding",
            "005_generalized_idempotency_binding",
            "006_tenant_scoped_idempotency_and_runtime_roles",
            "007_tenant_local_operation_bound_idempotency",
            "008_protected_request_context"
        ], versions);
    }

    [Fact]
    public async Task Upgrade_from_005_preserves_legacy_keys_and_enforces_bounded_replay_compatibility()
    {
        await using var testDatabase = await TemporaryUpgradeDatabase.CreateAsync(database.AdminConnectionString);
        await ApplyMigrationsThrough005Async(testDatabase.DatabaseConnectionString);

        await using var migrationDatabase = new MigrationDatabaseDataSource(testDatabase.DatabaseConnectionString);
        var seed = new DevelopmentSeedService(migrationDatabase, NullLogger<DevelopmentSeedService>.Instance);
        await seed.ApplyAsync(new TestHostEnvironment(), CancellationToken.None);

        var legacyCases = new[]
        {
            new LegacyCase("legacy08", "Legacy eight"),
            new LegacyCase("l" + new string('a', 30), "Legacy thirty one"),
            new LegacyCase("l" + new string('b', 31), "Legacy thirty two"),
            new LegacyCase("l" + new string('c', 127), "Legacy one hundred twenty eight")
        };
        var alder = await CustomerIdAsync(testDatabase.DatabaseConnectionString, "alder-finch");
        await InsertLegacyBindingsAsync(testDatabase.DatabaseConnectionString, alder, legacyCases);

        var loginSuffix = Guid.NewGuid().ToString("N")[..12];
        testDatabase.RuntimeLogins.AddRange([
            $"nk_upgrade_app_{loginSuffix}",
            $"nk_upgrade_platform_{loginSuffix}",
            $"nk_upgrade_audit_{loginSuffix}"
        ]);
        var options = new DatabaseOptions
        {
            MigrationConnectionString = testDatabase.DatabaseConnectionString,
            ApplicationConnectionString = RuntimeConnection(testDatabase.DatabaseConnectionString, testDatabase.RuntimeLogins[0]),
            PlatformConnectionString = RuntimeConnection(testDatabase.DatabaseConnectionString, testDatabase.RuntimeLogins[1]),
            AuditConnectionString = RuntimeConnection(testDatabase.DatabaseConnectionString, testDatabase.RuntimeLogins[2]),
            ContextCapability = $"upgrade-context-{Guid.NewGuid():N}-{Guid.NewGuid():N}"
        };
        var provisioner = new RuntimeDatabaseLoginProvisioner(
            migrationDatabase,
            options,
            NullLogger<RuntimeDatabaseLoginProvisioner>.Instance);
        var runner = new MigrationRunner(migrationDatabase, provisioner, NullLogger<MigrationRunner>.Instance);

        await runner.ApplyAsync(CancellationToken.None);

        await AssertLegacyBindingsPreservedAsync(testDatabase.DatabaseConnectionString, alder, legacyCases);
        await AssertNewShortDatabaseInsertRejectedAsync(testDatabase.DatabaseConnectionString, alder);

        await using var factory = new NkApiFactory(
            options.ApplicationConnectionString,
            options.PlatformConnectionString,
            options.AuditConnectionString,
            options.ContextCapability);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-NK-Dev-Subject", "alder-admin");

        foreach (var legacyCase in legacyCases)
        {
            using var replay = await CreateSiteAsync(client, alder, legacyCase.Key, legacyCase.Name);
            Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
            var site = await replay.Content.ReadFromJsonAsync<SiteSummary>();
            Assert.NotNull(site);
            Assert.Equal(legacyCase.SiteId, site.Id);
        }

        using (var newShort = await CreateSiteAsync(client, alder, "newshort", "Rejected new short key"))
        {
            Assert.Equal(HttpStatusCode.BadRequest, newShort.StatusCode);
        }

        var thirtyTwo = legacyCases.Single(value => value.Key.Length == 32);
        using (var payloadSubstitution = await CreateSiteAsync(client, alder, thirtyTwo.Key, "Substituted payload"))
        {
            Assert.Equal(HttpStatusCode.Conflict, payloadSubstitution.StatusCode);
        }

        using (var actorClient = factory.CreateClient())
        {
            actorClient.DefaultRequestHeaders.Add("X-NK-Dev-Subject", "northstar-admin");
            using var actorSubstitution = await CreateSiteAsync(actorClient, alder, thirtyTwo.Key, thirtyTwo.Name);
            Assert.Equal(HttpStatusCode.Conflict, actorSubstitution.StatusCode);
        }

        using (var operationSubstitution = await RemoveMembershipAsync(client, alder, Guid.NewGuid(), thirtyTwo.Key))
        {
            Assert.Equal(HttpStatusCode.Conflict, operationSubstitution.StatusCode);
        }

        var brightwell = await CustomerIdAsync(testDatabase.DatabaseConnectionString, "brightwell");
        using (var tenantClient = factory.CreateClient())
        {
            tenantClient.DefaultRequestHeaders.Add("X-NK-Dev-Subject", "harbour-admin");
            using var independent = await CreateSiteAsync(tenantClient, brightwell, thirtyTwo.Key, "Independent tenant binding");
            Assert.Equal(HttpStatusCode.Created, independent.StatusCode);
            var site = await independent.Content.ReadFromJsonAsync<SiteSummary>();
            Assert.NotNull(site);
            Assert.Equal(brightwell, site.CustomerId);
            Assert.NotEqual(thirtyTwo.SiteId, site.Id);
        }
    }

    [Fact]
    public async Task Upgrade_fails_without_modifying_genuinely_ambiguous_tenant_local_bindings()
    {
        await using var testDatabase = await TemporaryUpgradeDatabase.CreateAsync(database.AdminConnectionString);
        await ApplyMigrationsThroughAsync(testDatabase.DatabaseConnectionString, "006");
        await using var migrationDatabase = new MigrationDatabaseDataSource(testDatabase.DatabaseConnectionString);
        var seed = new DevelopmentSeedService(migrationDatabase, NullLogger<DevelopmentSeedService>.Instance);
        await seed.ApplyAsync(new TestHostEnvironment(), CancellationToken.None);
        var alder = await CustomerIdAsync(testDatabase.DatabaseConnectionString, "alder-finch");
        var ambiguousKey = $"ambiguous-{Guid.NewGuid():N}";

        await using (var connection = new NpgsqlConnection(testDatabase.DatabaseConnectionString))
        {
            await connection.OpenAsync();
            await using var insert = new NpgsqlCommand("""
                INSERT INTO nk.idempotency_records (
                    tenant_id, idempotency_key, operation, response_resource_id,
                    actor_subject, request_digest, result_code)
                VALUES
                    (@tenant_id, @key, 'site.create', gen_random_uuid(),
                     'alder-admin', repeat('1', 64), 'site.created'),
                    (@tenant_id, @key, 'membership.remove', gen_random_uuid(),
                     'alder-admin', repeat('2', 64), 'membership.remove.noop')
                """, connection);
            insert.Parameters.AddWithValue("tenant_id", alder);
            insert.Parameters.AddWithValue("key", ambiguousKey);
            await insert.ExecuteNonQueryAsync();

            var migrationSql = await MigrationSqlAsync("007_tenant_local_operation_bound_idempotency");
            await using var migration = new NpgsqlCommand(migrationSql, connection);
            var error = await Assert.ThrowsAsync<PostgresException>(() => migration.ExecuteNonQueryAsync());
            Assert.Equal("23505", error.SqlState);

            await using var count = new NpgsqlCommand("""
                SELECT count(*)
                FROM nk.idempotency_records
                WHERE tenant_id = @tenant_id AND idempotency_key = @key
                """, connection);
            count.Parameters.AddWithValue("tenant_id", alder);
            count.Parameters.AddWithValue("key", ambiguousKey);
            Assert.Equal(2L, await count.ExecuteScalarAsync());
        }
    }

    private static Task ApplyMigrationsThrough005Async(string connectionString) =>
        ApplyMigrationsThroughAsync(connectionString, "005");

    private static async Task ApplyMigrationsThroughAsync(string connectionString, string maximumPrefix)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using (var bootstrap = new NpgsqlCommand("""
            CREATE SCHEMA IF NOT EXISTS nk;
            CREATE TABLE IF NOT EXISTS nk.schema_migrations (
                version text PRIMARY KEY,
                applied_at timestamptz NOT NULL DEFAULT clock_timestamp()
            );
            """, connection))
        {
            await bootstrap.ExecuteNonQueryAsync();
        }

        var assembly = typeof(MigrationRunner).Assembly;
        var resources = assembly.GetManifestResourceNames()
            .Where(name => name.Contains(".Database.Migrations.", StringComparison.Ordinal) && name.EndsWith(".sql", StringComparison.Ordinal))
            .OrderBy(name => name, StringComparer.Ordinal)
            .Where(name => string.CompareOrdinal(MigrationVersion(name)[..3], maximumPrefix) <= 0)
            .ToArray();
        Assert.Equal(int.Parse(maximumPrefix, System.Globalization.CultureInfo.InvariantCulture), resources.Length);

        foreach (var resource in resources)
        {
            await using var stream = assembly.GetManifestResourceStream(resource)
                ?? throw new InvalidOperationException($"Migration resource {resource} is missing.");
            using var textReader = new StreamReader(stream);
            var sql = await textReader.ReadToEndAsync();
            await using var transaction = await connection.BeginTransactionAsync();
            await using (var command = new NpgsqlCommand(sql, connection, transaction))
            {
                await command.ExecuteNonQueryAsync();
            }
            await using (var record = new NpgsqlCommand(
                "INSERT INTO nk.schema_migrations (version) VALUES (@version)",
                connection,
                transaction))
            {
                record.Parameters.AddWithValue("version", MigrationVersion(resource));
                await record.ExecuteNonQueryAsync();
            }
            await transaction.CommitAsync();
        }
    }

    private static string MigrationVersion(string resource)
    {
        const string marker = ".Database.Migrations.";
        var start = resource.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
        return resource[start..^4];
    }

    private static async Task<string> MigrationSqlAsync(string version)
    {
        var assembly = typeof(MigrationRunner).Assembly;
        var suffix = $".Database.Migrations.{version}.sql";
        var resource = Assert.Single(assembly.GetManifestResourceNames(), name => name.EndsWith(suffix, StringComparison.Ordinal));
        await using var stream = assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"Migration resource {resource} is missing.");
        using var reader = new StreamReader(stream);
        return await reader.ReadToEndAsync();
    }

    private static async Task InsertLegacyBindingsAsync(
        string connectionString,
        Guid customerId,
        IEnumerable<LegacyCase> cases)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        foreach (var legacyCase in cases)
        {
            var canonical = SiteCreateCanonicalizer.Canonicalize(new CreateSiteRequest(legacyCase.Name, "Europe/London"));
            legacyCase.SiteId = Guid.NewGuid();
            legacyCase.RequestDigest = canonical.RequestDigest;
            await using var command = new NpgsqlCommand("""
                INSERT INTO nk.sites (id, tenant_id, name, time_zone)
                VALUES (@site_id, @tenant_id, @name, 'Europe/London');
                INSERT INTO nk.idempotency_records (
                    tenant_id, idempotency_key, operation, response_resource_id,
                    actor_subject, request_digest, result_code)
                VALUES (
                    @tenant_id, @key, 'site.create', @site_id,
                    'alder-admin', @request_digest, 'site.created');
                """, connection);
            command.Parameters.AddWithValue("site_id", legacyCase.SiteId);
            command.Parameters.AddWithValue("tenant_id", customerId);
            command.Parameters.AddWithValue("name", canonical.Name);
            command.Parameters.AddWithValue("key", legacyCase.Key);
            command.Parameters.AddWithValue("request_digest", canonical.RequestDigest);
            await command.ExecuteNonQueryAsync();
        }
    }

    private static async Task AssertLegacyBindingsPreservedAsync(
        string connectionString,
        Guid customerId,
        IReadOnlyCollection<LegacyCase> cases)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("""
            SELECT idempotency_key, operation, actor_subject, request_digest,
                   response_resource_id, result_code
            FROM nk.idempotency_records
            WHERE tenant_id = @tenant_id
            ORDER BY char_length(idempotency_key), idempotency_key
            """, connection);
        command.Parameters.AddWithValue("tenant_id", customerId);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<(string Key, string Operation, string Actor, string Digest, Guid Resource, string Result)>();
        while (await reader.ReadAsync())
        {
            rows.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetGuid(4), reader.GetString(5)));
        }

        Assert.Equal(cases.Count, rows.Count);
        foreach (var legacyCase in cases)
        {
            Assert.Contains(rows, row => row.Key == legacyCase.Key &&
                row.Operation == "site.create" &&
                row.Actor == "alder-admin" &&
                row.Digest == legacyCase.RequestDigest &&
                row.Resource == legacyCase.SiteId &&
                row.Result == "site.created");
        }
    }

    private static async Task AssertNewShortDatabaseInsertRejectedAsync(string connectionString, Guid customerId)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("""
            INSERT INTO nk.idempotency_records (
                tenant_id, idempotency_key, operation, response_resource_id,
                actor_subject, request_digest, result_code)
            VALUES (
                @tenant_id, 'newshort', 'site.create', gen_random_uuid(),
                'alder-admin', repeat('0', 64), 'site.created')
            """, connection);
        command.Parameters.AddWithValue("tenant_id", customerId);
        var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
        Assert.Equal("23514", error.SqlState);
    }

    private static async Task<Guid> CustomerIdAsync(string connectionString, string slug)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT id FROM nk.customers WHERE slug = @slug", connection);
        command.Parameters.AddWithValue("slug", slug);
        return (Guid)(await command.ExecuteScalarAsync() ?? throw new InvalidOperationException("Seeded customer is missing."));
    }

    private static string RuntimeConnection(string migrationConnectionString, string username)
    {
        var builder = new NpgsqlConnectionStringBuilder(migrationConnectionString)
        {
            Username = username,
            Password = $"upgrade-runtime-{username}-{Guid.NewGuid():N}",
            Pooling = true,
            MaxPoolSize = 5
        };
        return builder.ConnectionString;
    }

    private static async Task<HttpResponseMessage> CreateSiteAsync(HttpClient client, Guid tenantId, string key, string name)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/customers/{tenantId}/sites")
        {
            Content = JsonContent.Create(new CreateSiteRequest(name, "Europe/London"))
        };
        request.Headers.Add("Idempotency-Key", key);
        return await client.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> RemoveMembershipAsync(HttpClient client, Guid tenantId, Guid membershipId, string key)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/customers/{tenantId}/memberships/{membershipId}");
        request.Headers.Add("Idempotency-Key", key);
        return await client.SendAsync(request);
    }

    private sealed class LegacyCase(string key, string name)
    {
        public string Key { get; } = key;
        public string Name { get; } = name;
        public Guid SiteId { get; set; }
        public string RequestDigest { get; set; } = string.Empty;
    }

    private sealed class TestHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "NkPlatform.ControlApi.IntegrationTests";
        public string ContentRootPath { get; set; } = Directory.GetCurrentDirectory();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class TemporaryUpgradeDatabase : IAsyncDisposable
    {
        private readonly string adminConnectionString;
        private readonly string databaseName;

        private TemporaryUpgradeDatabase(string adminConnectionString, string databaseName, string databaseConnectionString)
        {
            this.adminConnectionString = adminConnectionString;
            this.databaseName = databaseName;
            DatabaseConnectionString = databaseConnectionString;
        }

        public string DatabaseConnectionString { get; }
        public List<string> RuntimeLogins { get; } = [];

        public static async Task<TemporaryUpgradeDatabase> CreateAsync(string adminConnectionString)
        {
            var databaseName = $"nk_upgrade_test_{Guid.NewGuid():N}";
            await using (var admin = new NpgsqlConnection(adminConnectionString))
            {
                await admin.OpenAsync();
                await using var create = new NpgsqlCommand($"CREATE DATABASE \"{databaseName}\"", admin);
                await create.ExecuteNonQueryAsync();
            }

            var builder = new NpgsqlConnectionStringBuilder(adminConnectionString) { Database = databaseName };
            return new TemporaryUpgradeDatabase(adminConnectionString, databaseName, builder.ConnectionString);
        }

        public async ValueTask DisposeAsync()
        {
            await using var admin = new NpgsqlConnection(adminConnectionString);
            await admin.OpenAsync();
            await using (var terminate = new NpgsqlCommand("""
                SELECT pg_terminate_backend(pid)
                FROM pg_stat_activity
                WHERE datname = @database_name AND pid <> pg_backend_pid()
                """, admin))
            {
                terminate.Parameters.AddWithValue("database_name", databaseName);
                await terminate.ExecuteNonQueryAsync();
            }
            await using (var dropDatabase = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{databaseName}\"", admin))
            {
                await dropDatabase.ExecuteNonQueryAsync();
            }
            foreach (var login in RuntimeLogins)
            {
                var quotedLogin = new NpgsqlCommandBuilder().QuoteIdentifier(login);
                await using var dropLogin = new NpgsqlCommand($"DROP ROLE IF EXISTS {quotedLogin}", admin);
                await dropLogin.ExecuteNonQueryAsync();
            }
        }
    }
}
