using NkPlatform.ControlApi.Configuration;
using Npgsql;

namespace NkPlatform.ControlApi.Data;

public sealed class RuntimeDatabaseLoginProvisioner(
    MigrationDatabaseDataSource migrationDatabase,
    DatabaseOptions options,
    ILogger<RuntimeDatabaseLoginProvisioner> logger)
{
    private static readonly string[] ProtectedRoles = ["nk_app", "nk_platform_app", "nk_audit_writer"];

    public async Task ApplyAsync(CancellationToken cancellationToken)
    {
        DatabaseSecretPolicy.ThrowIfInvalid(options, migrationMode: true);
        var migration = new NpgsqlConnectionStringBuilder(options.MigrationConnectionString);
        var specifications = new[]
        {
            Parse(options.ApplicationConnectionString, "nk_app"),
            Parse(options.PlatformConnectionString, "nk_platform_app"),
            Parse(options.AuditConnectionString, "nk_audit_writer")
        };

        if (specifications.Select(value => value.Login).Distinct(StringComparer.Ordinal).Count() != specifications.Length)
        {
            throw new InvalidOperationException("Each runtime database path requires a distinct login.");
        }

        if (specifications.Any(value => string.Equals(value.Login, migration.Username, StringComparison.Ordinal)))
        {
            throw new InvalidOperationException("A runtime database login must not reuse the migration/bootstrap login.");
        }

        if (specifications.Any(value => !string.Equals(value.Database, migration.Database, StringComparison.Ordinal)))
        {
            throw new InvalidOperationException("Runtime and migration database connections must target the same database.");
        }

        if (specifications.Any(value => string.Equals(value.Password, options.ContextCapability, StringComparison.Ordinal)))
        {
            throw new InvalidOperationException("The request-context capability must be distinct from every runtime database password.");
        }

        await using var connection = await migrationDatabase.DataSource.OpenConnectionAsync(cancellationToken);
        foreach (var specification in specifications)
        {
            await ProvisionAsync(connection, specification, cancellationToken);
            logger.LogInformation(
                "Provisioned least-privilege runtime database login for {DatabaseRole}",
                specification.ExpectedRole);
        }

        await ProvisionContextCapabilityAsync(connection, cancellationToken);
    }

    private async Task ProvisionContextCapabilityAsync(
        NpgsqlConnection connection,
        CancellationToken cancellationToken)
    {
        const string sql = """
            INSERT INTO nk.request_context_credentials (singleton, secret_digest)
            VALUES (true, public.digest(convert_to(@capability, 'UTF8'), 'sha256'))
            ON CONFLICT (singleton) DO UPDATE SET secret_digest = EXCLUDED.secret_digest
            """;
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("capability", options.ContextCapability);
        await command.ExecuteNonQueryAsync(cancellationToken);
        logger.LogInformation("Provisioned the database request-context capability digest");
    }

    private static RuntimeLoginSpecification Parse(string connectionString, string expectedRole)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        if (string.IsNullOrWhiteSpace(builder.Username) || string.IsNullOrWhiteSpace(builder.Password))
        {
            throw new InvalidOperationException($"The {expectedRole} runtime connection requires an explicit username and password.");
        }

        if (ProtectedRoles.Contains(builder.Username, StringComparer.Ordinal))
        {
            throw new InvalidOperationException($"The group role {builder.Username} cannot be used as a runtime login.");
        }

        return new RuntimeLoginSpecification(builder.Username, builder.Password, builder.Database ?? string.Empty, expectedRole);
    }

    private static async Task ProvisionAsync(
        NpgsqlConnection connection,
        RuntimeLoginSpecification specification,
        CancellationToken cancellationToken)
    {
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var exists = false;
        await using (var existsCommand = new NpgsqlCommand(
            "SELECT EXISTS (SELECT 1 FROM pg_catalog.pg_roles WHERE rolname = @login)",
            connection,
            transaction))
        {
            existsCommand.Parameters.AddWithValue("login", specification.Login);
            exists = (bool)(await existsCommand.ExecuteScalarAsync(cancellationToken) ?? false);
        }

        if (exists)
        {
            await RejectUnexpectedMembershipsAsync(connection, transaction, specification, cancellationToken);
        }

        var roleSql = await FormatRoleSqlAsync(connection, transaction, specification, exists, cancellationToken);
        await using (var roleCommand = new NpgsqlCommand(roleSql, connection, transaction))
        {
            await roleCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        var quotedLogin = new NpgsqlCommandBuilder().QuoteIdentifier(specification.Login);
        await using (var membershipCommand = new NpgsqlCommand($"""
            REVOKE nk_app, nk_platform_app, nk_audit_writer FROM {quotedLogin};
            GRANT {specification.ExpectedRole} TO {quotedLogin};
            """, connection, transaction))
        {
            await membershipCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    private static async Task RejectUnexpectedMembershipsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        RuntimeLoginSpecification specification,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT granted.rolname
            FROM pg_catalog.pg_auth_members memberships
            JOIN pg_catalog.pg_roles member ON member.oid = memberships.member
            JOIN pg_catalog.pg_roles granted ON granted.oid = memberships.roleid
            WHERE member.rolname = @login
              AND granted.rolname <> @expected_role
            ORDER BY granted.rolname
            """;
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue("login", specification.Login);
        command.Parameters.AddWithValue("expected_role", specification.ExpectedRole);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (await reader.ReadAsync(cancellationToken))
        {
            throw new InvalidOperationException(
                $"Runtime database login {specification.Login} has an unexpected role membership and will not be modified automatically.");
        }
    }

    private static async Task<string> FormatRoleSqlAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        RuntimeLoginSpecification specification,
        bool exists,
        CancellationToken cancellationToken)
    {
        var format = exists
            ? "ALTER ROLE %I WITH LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOREPLICATION NOBYPASSRLS PASSWORD %L"
            : "CREATE ROLE %I WITH LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOREPLICATION NOBYPASSRLS PASSWORD %L";
        await using var command = new NpgsqlCommand(
            "SELECT pg_catalog.format(@format, @login, @password)",
            connection,
            transaction);
        command.Parameters.AddWithValue("format", format);
        command.Parameters.AddWithValue("login", specification.Login);
        command.Parameters.AddWithValue("password", specification.Password);
        return (string)(await command.ExecuteScalarAsync(cancellationToken)
            ?? throw new InvalidOperationException("PostgreSQL did not produce runtime-login provisioning SQL."));
    }

    private sealed record RuntimeLoginSpecification(
        string Login,
        string Password,
        string Database,
        string ExpectedRole);
}
