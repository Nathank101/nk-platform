using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Npgsql;

namespace NkPlatform.ControlApi.Data;

internal sealed record IdempotencyBinding(
    Guid TenantId,
    string Operation,
    string ActorSubject,
    string RequestDigest,
    Guid ResponseResourceId,
    string ResultCode);

internal static class IdempotencyStore
{
    public static Task AcquireTenantQuotaLockAsync(
        DatabaseSession session,
        Guid tenantId,
        CancellationToken cancellationToken) =>
        AcquireLockAsync(session, $"nk.idempotency.quota.v1\n{tenantId:D}", cancellationToken);

    public static async Task AcquireKeyLockAsync(
        DatabaseSession session,
        Guid tenantId,
        string idempotencyKey,
        CancellationToken cancellationToken)
    {
        var lockMaterial = $"nk.idempotency.v2\n{tenantId:D}\n{idempotencyKey.Length}:{idempotencyKey}";
        await AcquireLockAsync(session, lockMaterial, cancellationToken);
    }

    public static async Task<bool> HasCapacityAsync(
        DatabaseSession session,
        Guid tenantId,
        int maxRecordsPerTenant,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SELECT count(*) < @maximum FROM nk.idempotency_records WHERE tenant_id = @tenant_id",
            session.Connection,
            session.Transaction);
        command.Parameters.AddWithValue("maximum", maxRecordsPerTenant);
        command.Parameters.AddWithValue("tenant_id", tenantId);
        return (bool)(await command.ExecuteScalarAsync(cancellationToken) ?? false);
    }

    private static async Task AcquireLockAsync(
        DatabaseSession session,
        string lockMaterial,
        CancellationToken cancellationToken)
    {
        var lockDigest = SHA256.HashData(Encoding.UTF8.GetBytes(lockMaterial));
        var lockKey = BinaryPrimitives.ReadInt64BigEndian(lockDigest);
        await using var command = new NpgsqlCommand(
            "SELECT pg_advisory_xact_lock(@lock_key)",
            session.Connection,
            session.Transaction);
        command.Parameters.AddWithValue("lock_key", lockKey);
        await command.ExecuteScalarAsync(cancellationToken);
    }

    public static async Task<IdempotencyBinding?> ReadForTenantAsync(
        DatabaseSession session,
        Guid tenantId,
        string idempotencyKey,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT tenant_id, operation, actor_subject, request_digest,
                   response_resource_id, result_code
            FROM nk.idempotency_records
            WHERE tenant_id = @tenant_id AND idempotency_key = @key
            """;
        await using var command = new NpgsqlCommand(sql, session.Connection, session.Transaction);
        command.Parameters.AddWithValue("tenant_id", tenantId);
        command.Parameters.AddWithValue("key", idempotencyKey);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new IdempotencyBinding(
                reader.GetGuid(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetGuid(4),
                reader.GetString(5))
            : null;
    }

    public static async Task<bool> TryInsertAsync(
        DatabaseSession session,
        string idempotencyKey,
        IdempotencyBinding binding,
        CancellationToken cancellationToken)
    {
        const string sql = """
            INSERT INTO nk.idempotency_records (
                tenant_id, idempotency_key, operation, actor_subject, request_digest,
                response_resource_id, result_code)
            VALUES (
                @tenant_id, @key, @operation, @actor_subject, @request_digest,
                @response_resource_id, @result_code)
            ON CONFLICT (tenant_id, idempotency_key) DO NOTHING
            """;
        await using var command = new NpgsqlCommand(sql, session.Connection, session.Transaction);
        command.Parameters.AddWithValue("tenant_id", binding.TenantId);
        command.Parameters.AddWithValue("key", idempotencyKey);
        command.Parameters.AddWithValue("operation", binding.Operation);
        command.Parameters.AddWithValue("actor_subject", binding.ActorSubject);
        command.Parameters.AddWithValue("request_digest", binding.RequestDigest);
        command.Parameters.AddWithValue("response_resource_id", binding.ResponseResourceId);
        command.Parameters.AddWithValue("result_code", binding.ResultCode);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }
}
