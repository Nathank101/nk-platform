using System.Text.Json;
using Npgsql;
using NpgsqlTypes;

namespace NkPlatform.ControlApi.Data;

public sealed record AuditWriteRequest(
    Guid? TenantId,
    Guid? ProviderId,
    string ActorSubject,
    string Action,
    string ResourceType,
    Guid? ResourceId,
    string Outcome,
    string CorrelationId,
    IReadOnlyDictionary<string, object?> Metadata);

public interface IAuditWriter
{
    Task WriteAsync(AuditWriteRequest request, CancellationToken cancellationToken);
}

public sealed class AuditWriter(DatabaseSessionFactory sessions) : IAuditWriter
{
    public async Task WriteAsync(AuditWriteRequest request, CancellationToken cancellationToken)
    {
        await using var session = await sessions.OpenAsync(new DatabaseScope(
            DatabaseRole.AuditWriter,
            request.ActorSubject,
            request.TenantId,
            request.ProviderId,
            request.CorrelationId), cancellationToken);

        await WriteInSessionAsync(session, request, cancellationToken);
        await session.CommitAsync(cancellationToken);
    }

    public static async Task WriteInSessionAsync(
        DatabaseSession session,
        AuditWriteRequest request,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT nk.append_audit_event(
                @actor_subject, @provider_id, @tenant_id, @action, @resource_type,
                @resource_id, @outcome, @correlation_id, @metadata)
            """;
        await using var command = new NpgsqlCommand(sql, session.Connection, session.Transaction);
        command.Parameters.AddWithValue("actor_subject", request.ActorSubject);
        command.Parameters.Add(new NpgsqlParameter("provider_id", NpgsqlDbType.Uuid) { Value = (object?)request.ProviderId ?? DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter("tenant_id", NpgsqlDbType.Uuid) { Value = (object?)request.TenantId ?? DBNull.Value });
        command.Parameters.AddWithValue("action", request.Action);
        command.Parameters.AddWithValue("resource_type", request.ResourceType);
        command.Parameters.Add(new NpgsqlParameter("resource_id", NpgsqlDbType.Uuid) { Value = (object?)request.ResourceId ?? DBNull.Value });
        command.Parameters.AddWithValue("outcome", request.Outcome);
        command.Parameters.AddWithValue("correlation_id", request.CorrelationId);
        command.Parameters.Add(new NpgsqlParameter("metadata", NpgsqlDbType.Jsonb)
        {
            Value = JsonSerializer.Serialize(request.Metadata)
        });
        await command.ExecuteScalarAsync(cancellationToken);
    }
}
