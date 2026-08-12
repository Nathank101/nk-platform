using Npgsql;

namespace NkPlatform.ControlApi.Data;

public sealed class DatabaseSessionFactory(NpgsqlDataSource dataSource)
{
    public async Task<DatabaseSession> OpenAsync(DatabaseScope scope, CancellationToken cancellationToken)
    {
        var connection = await dataSource.OpenConnectionAsync(cancellationToken);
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
                SELECT
                    set_config('nk.subject', @subject, true),
                    set_config('nk.tenant_id', @tenant_id, true),
                    set_config('nk.provider_id', @provider_id, true),
                    set_config('nk.correlation_id', @correlation_id, true)
                """;

            await using var contextCommand = new NpgsqlCommand(contextSql, connection, transaction);
            contextCommand.Parameters.AddWithValue("subject", scope.Subject);
            contextCommand.Parameters.AddWithValue("tenant_id", scope.TenantId?.ToString() ?? string.Empty);
            contextCommand.Parameters.AddWithValue("provider_id", scope.ProviderId?.ToString() ?? string.Empty);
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
