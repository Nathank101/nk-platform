using NkPlatform.ControlApi.Configuration;
using Npgsql;
using NpgsqlTypes;

namespace NkPlatform.ControlApi.Data;

public sealed class DatabaseSessionFactory(RuntimeDatabaseDataSources dataSources, DatabaseOptions options)
{
    public async Task<DatabaseSession> OpenAsync(DatabaseScope scope, CancellationToken cancellationToken)
    {
        var connection = await dataSources.ForRole(scope.Role).OpenConnectionAsync(cancellationToken);
        var transaction = await connection.BeginTransactionAsync(cancellationToken);

        try
        {
            var role = scope.Role switch
            {
                DatabaseRole.Application => "nk_app",
                DatabaseRole.Platform => "nk_platform_app",
                DatabaseRole.AuditWriter => "nk_audit_writer",
                _ => throw new ArgumentOutOfRangeException(nameof(scope))
            };

            await using (var roleCommand = new NpgsqlCommand($"SET LOCAL ROLE {role}", connection, transaction))
            {
                await roleCommand.ExecuteNonQueryAsync(cancellationToken);
            }

            const string contextSql = """
                SELECT nk.establish_request_context(
                    @capability, @subject, @tenant_id, @provider_id, @correlation_id)
                """;

            await using var contextCommand = new NpgsqlCommand(contextSql, connection, transaction);
            contextCommand.Parameters.AddWithValue("capability", options.ContextCapability);
            contextCommand.Parameters.AddWithValue("subject", scope.Subject);
            contextCommand.Parameters.Add(new NpgsqlParameter("tenant_id", NpgsqlDbType.Uuid)
            {
                Value = (object?)scope.TenantId ?? DBNull.Value
            });
            contextCommand.Parameters.Add(new NpgsqlParameter("provider_id", NpgsqlDbType.Uuid)
            {
                Value = (object?)scope.ProviderId ?? DBNull.Value
            });
            contextCommand.Parameters.AddWithValue("correlation_id", scope.CorrelationId ?? string.Empty);
            await contextCommand.ExecuteNonQueryAsync(cancellationToken);

            return new DatabaseSession(connection, transaction);
        }
        catch
        {
            await transaction.DisposeAsync();
            await connection.DisposeAsync();
            throw;
        }
    }
}
