using Npgsql;

namespace NkPlatform.ControlApi.Data;

public sealed class RuntimeDatabasePrivilegeValidator(
    RuntimeDatabaseDataSources dataSources,
    ILogger<RuntimeDatabasePrivilegeValidator> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await ValidateAsync(dataSources.Application, "nk_app", cancellationToken);
        await ValidateAsync(dataSources.Platform, "nk_platform_app", cancellationToken);
        await ValidateAsync(dataSources.Audit, "nk_audit_writer", cancellationToken);
        logger.LogInformation("Validated least-privilege runtime database logins");
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private static async Task ValidateAsync(
        NpgsqlDataSource dataSource,
        string expectedRole,
        CancellationToken cancellationToken)
    {
        const string identitySql = """
            SELECT current_user,
                   login.rolsuper,
                   login.rolcreatedb,
                   login.rolcreaterole,
                   login.rolinherit,
                   login.rolreplication,
                   login.rolbypassrls,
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
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var violations = new List<string>();
        string login;
        await using (var command = new NpgsqlCommand(identitySql, connection))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken))
            {
                throw new InvalidOperationException("The runtime database login could not be inspected.");
            }

            login = reader.GetString(0);
            var elevated = reader.GetBoolean(1) || reader.GetBoolean(2) || reader.GetBoolean(3) ||
                reader.GetBoolean(4) || reader.GetBoolean(5) || reader.GetBoolean(6);
            var memberships = reader.GetFieldValue<string[]>(7);
            if (elevated)
            {
                violations.Add("elevated-login-attributes");
            }
            if (memberships.Length != 1 || !string.Equals(memberships[0], expectedRole, StringComparison.Ordinal))
            {
                violations.Add("direct-role-membership");
            }
            if (reader.GetBoolean(8) || reader.GetBoolean(9) || !reader.GetBoolean(10))
            {
                violations.Add("direct-role-membership-options");
            }
        }

        const string privilegeSql = """
            SELECT
                EXISTS (
                    SELECT 1
                    FROM pg_catalog.pg_roles expected
                    WHERE expected.rolname = @expected_role
                      AND (expected.rolcanlogin OR expected.rolsuper OR expected.rolcreatedb OR
                           expected.rolcreaterole OR expected.rolinherit OR expected.rolreplication OR
                           expected.rolbypassrls)),
                EXISTS (
                    SELECT 1
                    FROM pg_catalog.pg_roles candidate
                    WHERE candidate.rolname NOT IN (current_user, @expected_role)
                      AND pg_catalog.pg_has_role(current_user, candidate.oid, 'SET')),
                EXISTS (
                    SELECT 1
                    FROM pg_catalog.pg_database database
                    WHERE database.datdba IN (
                        (SELECT oid FROM pg_catalog.pg_roles WHERE rolname = current_user),
                        (SELECT oid FROM pg_catalog.pg_roles WHERE rolname = @expected_role))),
                EXISTS (
                    SELECT 1
                    FROM pg_catalog.pg_namespace namespace
                    WHERE namespace.nspowner IN (
                        (SELECT oid FROM pg_catalog.pg_roles WHERE rolname = current_user),
                        (SELECT oid FROM pg_catalog.pg_roles WHERE rolname = @expected_role))),
                EXISTS (
                    SELECT 1
                    FROM pg_catalog.pg_class relation
                    WHERE relation.relkind IN ('r', 'p', 'v', 'm', 'S', 'f')
                      AND relation.relowner IN (
                          (SELECT oid FROM pg_catalog.pg_roles WHERE rolname = current_user),
                          (SELECT oid FROM pg_catalog.pg_roles WHERE rolname = @expected_role))),
                EXISTS (
                    SELECT 1
                    FROM pg_catalog.pg_proc procedure
                    JOIN pg_catalog.pg_namespace namespace ON namespace.oid = procedure.pronamespace
                    WHERE namespace.nspname = 'nk'
                      AND procedure.proowner IN (
                          (SELECT oid FROM pg_catalog.pg_roles WHERE rolname = current_user),
                          (SELECT oid FROM pg_catalog.pg_roles WHERE rolname = @expected_role))),
                pg_catalog.has_database_privilege(current_user, current_database(), 'CREATE') OR
                    pg_catalog.has_database_privilege(@expected_role, current_database(), 'CREATE'),
                EXISTS (
                    SELECT 1
                    FROM pg_catalog.pg_namespace namespace
                    WHERE namespace.nspname NOT LIKE 'pg_temp_%'
                      AND namespace.nspname NOT LIKE 'pg_toast_temp_%'
                      AND (pg_catalog.has_schema_privilege(current_user, namespace.oid, 'CREATE') OR
                           pg_catalog.has_schema_privilege(@expected_role, namespace.oid, 'CREATE'))),
                COALESCE((
                    SELECT pg_catalog.has_table_privilege(
                               current_user, relation.oid, 'INSERT,UPDATE,DELETE,TRUNCATE') OR
                           pg_catalog.has_table_privilege(
                               @expected_role, relation.oid, 'INSERT,UPDATE,DELETE,TRUNCATE')
                    FROM pg_catalog.pg_class relation
                    JOIN pg_catalog.pg_namespace namespace ON namespace.oid = relation.relnamespace
                    WHERE namespace.nspname = 'nk' AND relation.relname = 'schema_migrations'
                ), true),
                COALESCE((
                    SELECT pg_catalog.has_table_privilege(
                               current_user, relation.oid, 'UPDATE,DELETE,TRUNCATE') OR
                           pg_catalog.has_table_privilege(
                               @expected_role, relation.oid, 'UPDATE,DELETE,TRUNCATE')
                    FROM pg_catalog.pg_class relation
                    JOIN pg_catalog.pg_namespace namespace ON namespace.oid = relation.relnamespace
                    WHERE namespace.nspname = 'nk' AND relation.relname = 'audit_events'
                ), true),
                COALESCE((
                    SELECT pg_catalog.has_table_privilege(
                               current_user, relation.oid,
                               'SELECT,INSERT,UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER') OR
                           pg_catalog.has_table_privilege(
                               @expected_role, relation.oid,
                               'SELECT,INSERT,UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER')
                    FROM pg_catalog.pg_class relation
                    JOIN pg_catalog.pg_namespace namespace ON namespace.oid = relation.relnamespace
                    WHERE namespace.nspname = 'nk' AND relation.relname = 'request_context_credentials'
                ), true),
                COALESCE((
                    SELECT pg_catalog.has_table_privilege(
                               current_user, relation.oid,
                               'SELECT,INSERT,UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER') OR
                           pg_catalog.has_table_privilege(
                               @expected_role, relation.oid,
                               'SELECT,INSERT,UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER')
                    FROM pg_catalog.pg_class relation
                    JOIN pg_catalog.pg_namespace namespace ON namespace.oid = relation.relnamespace
                    WHERE namespace.nspname = 'nk' AND relation.relname = 'request_contexts'
                ), true)
            """;
        await using (var command = new NpgsqlCommand(privilegeSql, connection))
        {
            command.Parameters.AddWithValue("expected_role", expectedRole);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                throw new InvalidOperationException("The runtime database privilege surface could not be inspected.");
            }

            var labels = new[]
            {
                "expected-role-attributes",
                "recursive-set-role",
                "database-ownership",
                "schema-ownership",
                "relation-ownership",
                "security-function-ownership",
                "database-create",
                "schema-create",
                "migration-history-mutation",
                "audit-evidence-mutation",
                "context-credential-access",
                "request-context-storage-access"
            };
            for (var index = 0; index < labels.Length; index++)
            {
                if (reader.GetBoolean(index))
                {
                    violations.Add(labels[index]);
                }
            }
        }

        if (violations.Count > 0)
        {
            throw new InvalidOperationException(
                $"Runtime database login {login} violates the least-privilege contract for {expectedRole}: {string.Join(", ", violations)}.");
        }
    }
}
