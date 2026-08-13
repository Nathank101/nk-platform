using System.Text.Json;
using NkPlatform.ControlApi.Api;
using NkPlatform.ControlApi.Configuration;
using Npgsql;

namespace NkPlatform.ControlApi.Data;

public enum CreateSiteDisposition
{
    Created,
    Replayed,
    Conflict,
    CapacityExceeded,
    LowEntropyRejected
}

public sealed record CreateSiteOperationResult(CreateSiteDisposition Disposition, SiteSummary? Site);

public enum RemoveMembershipDisposition
{
    Removed,
    NoOp,
    Replayed,
    Conflict,
    CapacityExceeded,
    LowEntropyRejected
}

public sealed record RemoveMembershipOperationResult(RemoveMembershipDisposition Disposition);

public sealed class ControlPlaneRepository(
    DatabaseSessionFactory sessions,
    AccessService access,
    IdempotencyOptions idempotencyOptions)
{
    public async Task<IReadOnlyList<ServiceProviderSummary>> ListServiceProvidersAsync(string subject, CancellationToken cancellationToken)
    {
        await using var session = await sessions.OpenAsync(new DatabaseScope(DatabaseRole.Platform, subject), cancellationToken);
        await using var command = new NpgsqlCommand("SELECT id, name, slug FROM nk.service_providers ORDER BY name", session.Connection, session.Transaction);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var results = new List<ServiceProviderSummary>();
        while (await reader.ReadAsync(cancellationToken))
        {
            results.Add(new ServiceProviderSummary(reader.GetGuid(0), reader.GetString(1), reader.GetString(2)));
        }

        return results;
    }

    public async Task<IReadOnlyList<CustomerSummary>> ListCustomersAsync(string subject, Guid providerId, CancellationToken cancellationToken)
    {
        await using var session = await sessions.OpenAsync(new DatabaseScope(DatabaseRole.Application, subject, ProviderId: providerId), cancellationToken);
        const string sql = "SELECT id, service_provider_id, name, slug FROM nk.customers WHERE service_provider_id = @provider_id ORDER BY name";
        await using var command = new NpgsqlCommand(sql, session.Connection, session.Transaction);
        command.Parameters.AddWithValue("provider_id", providerId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var results = new List<CustomerSummary>();
        while (await reader.ReadAsync(cancellationToken))
        {
            results.Add(new CustomerSummary(reader.GetGuid(0), reader.GetGuid(1), reader.GetString(2), reader.GetString(3)));
        }

        return results;
    }

    public async Task<CustomerSummary?> GetCustomerAsync(string subject, Guid customerId, CancellationToken cancellationToken)
    {
        await using var session = await OpenCustomerReadSessionAsync(subject, customerId, cancellationToken);
        const string sql = "SELECT id, service_provider_id, name, slug FROM nk.customers WHERE id = @customer_id";
        await using var command = new NpgsqlCommand(sql, session.Connection, session.Transaction);
        command.Parameters.AddWithValue("customer_id", customerId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new CustomerSummary(reader.GetGuid(0), reader.GetGuid(1), reader.GetString(2), reader.GetString(3))
            : null;
    }

    public async Task<IReadOnlyList<SiteSummary>> ListSitesAsync(string subject, Guid customerId, CancellationToken cancellationToken)
    {
        await using var session = await OpenCustomerReadSessionAsync(subject, customerId, cancellationToken);
        const string sql = "SELECT id, tenant_id, name, time_zone, created_at FROM nk.sites WHERE tenant_id = @tenant_id ORDER BY name";
        await using var command = new NpgsqlCommand(sql, session.Connection, session.Transaction);
        command.Parameters.AddWithValue("tenant_id", customerId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var results = new List<SiteSummary>();
        while (await reader.ReadAsync(cancellationToken))
        {
            results.Add(new SiteSummary(reader.GetGuid(0), reader.GetGuid(1), reader.GetString(2), reader.GetString(3), reader.GetDateTime(4)));
        }

        return results;
    }

    public async Task<CreateSiteOperationResult> CreateSiteAsync(
        string subject,
        Guid customerId,
        CanonicalCreateSiteRequest request,
        string idempotencyKey,
        string correlationId,
        CancellationToken cancellationToken)
    {
        await using var session = await sessions.OpenAsync(new DatabaseScope(
            DatabaseRole.Application,
            subject,
            TenantId: customerId,
            CorrelationId: correlationId), cancellationToken);
        const string operation = "site.create";
        await IdempotencyStore.AcquireTenantQuotaLockAsync(session, customerId, cancellationToken);
        await IdempotencyStore.AcquireKeyLockAsync(session, customerId, idempotencyKey, cancellationToken);
        var existingBinding = await IdempotencyStore.ReadForTenantAsync(
            session, customerId, idempotencyKey, cancellationToken);

        if (existingBinding is not null)
        {
            var bindingMatches = string.Equals(existingBinding.Operation, operation, StringComparison.Ordinal) &&
                string.Equals(existingBinding.ActorSubject, subject, StringComparison.Ordinal) &&
                string.Equals(existingBinding.RequestDigest, request.RequestDigest, StringComparison.Ordinal) &&
                string.Equals(existingBinding.ResultCode, "site.created", StringComparison.Ordinal);
            if (!bindingMatches)
            {
                var existingSiteId = string.Equals(existingBinding.Operation, operation, StringComparison.Ordinal) &&
                    string.Equals(existingBinding.ResultCode, "site.created", StringComparison.Ordinal)
                        ? existingBinding.ResponseResourceId
                        : (Guid?)null;
                return await CommitSiteConflictAsync(
                    session, customerId, subject, existingSiteId,
                    correlationId, "request_binding_mismatch", cancellationToken);
            }

            var existingSite = await ReadSiteByIdAsync(
                session, customerId, existingBinding.ResponseResourceId, cancellationToken)
                ?? throw new InvalidOperationException("An idempotency binding referenced a missing site.");

            await AuditWriter.WriteInSessionAsync(session, new AuditWriteRequest(
                TenantId: customerId,
                ProviderId: null,
                ActorSubject: subject,
                Action: "site.create.replayed",
                ResourceType: "site",
                ResourceId: existingSite.Id,
                Outcome: "success",
                CorrelationId: correlationId,
                Metadata: new Dictionary<string, object?>()), cancellationToken);
            await session.CommitAsync(cancellationToken);
            return new CreateSiteOperationResult(CreateSiteDisposition.Replayed, existingSite);
        }

        if (idempotencyKey.Length < 32)
        {
            return new CreateSiteOperationResult(CreateSiteDisposition.LowEntropyRejected, null);
        }

        if (!await IdempotencyStore.HasCapacityAsync(
            session, customerId, idempotencyOptions.MaxRecordsPerTenant, cancellationToken))
        {
            await AuditWriter.WriteInSessionAsync(session, new AuditWriteRequest(
                TenantId: customerId,
                ProviderId: null,
                ActorSubject: subject,
                Action: "site.create.capacity-exceeded",
                ResourceType: "site",
                ResourceId: null,
                Outcome: "denied",
                CorrelationId: correlationId,
                Metadata: new Dictionary<string, object?>
                {
                    ["operation"] = operation,
                    ["reason"] = "tenant_idempotency_capacity"
                }), cancellationToken);
            await session.CommitAsync(cancellationToken);
            return new CreateSiteOperationResult(CreateSiteDisposition.CapacityExceeded, null);
        }

        var siteId = Guid.NewGuid();
        var claimed = await IdempotencyStore.TryInsertAsync(
            session,
            idempotencyKey,
            new IdempotencyBinding(
                customerId, operation, subject, request.RequestDigest, siteId, "site.created"),
            cancellationToken);
        if (!claimed)
        {
            return await CommitSiteConflictAsync(
                session, customerId, subject, null, correlationId,
                "binding_scope_mismatch", cancellationToken);
        }

        const string insertSql = """
            INSERT INTO nk.sites (id, tenant_id, name, time_zone)
            VALUES (@site_id, @tenant_id, @name, @time_zone)
            RETURNING id, tenant_id, name, time_zone, created_at
            """;
        SiteSummary site;
        await using (var insertCommand = new NpgsqlCommand(insertSql, session.Connection, session.Transaction))
        {
            insertCommand.Parameters.AddWithValue("site_id", siteId);
            insertCommand.Parameters.AddWithValue("tenant_id", customerId);
            insertCommand.Parameters.AddWithValue("name", request.Name);
            insertCommand.Parameters.AddWithValue("time_zone", request.TimeZone);
            await using var reader = await insertCommand.ExecuteReaderAsync(cancellationToken);
            await reader.ReadAsync(cancellationToken);
            site = new SiteSummary(reader.GetGuid(0), reader.GetGuid(1), reader.GetString(2), reader.GetString(3), reader.GetDateTime(4));
        }

        await AuditWriter.WriteInSessionAsync(session, new AuditWriteRequest(
            TenantId: customerId,
            ProviderId: null,
            ActorSubject: subject,
            Action: "site.created",
            ResourceType: "site",
            ResourceId: site.Id,
            Outcome: "success",
            CorrelationId: correlationId,
            Metadata: new Dictionary<string, object?>()), cancellationToken);

        await session.CommitAsync(cancellationToken);
        return new CreateSiteOperationResult(CreateSiteDisposition.Created, site);
    }

    private static async Task<SiteSummary?> ReadSiteByIdAsync(
        DatabaseSession session,
        Guid tenantId,
        Guid siteId,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT id, tenant_id, name, time_zone, created_at
            FROM nk.sites
            WHERE tenant_id = @tenant_id AND id = @site_id
            """;
        await using var command = new NpgsqlCommand(sql, session.Connection, session.Transaction);
        command.Parameters.AddWithValue("tenant_id", tenantId);
        command.Parameters.AddWithValue("site_id", siteId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new SiteSummary(reader.GetGuid(0), reader.GetGuid(1), reader.GetString(2), reader.GetString(3), reader.GetDateTime(4))
            : null;
    }

    private static async Task<CreateSiteOperationResult> CommitSiteConflictAsync(
        DatabaseSession session,
        Guid customerId,
        string subject,
        Guid? resourceId,
        string correlationId,
        string reason,
        CancellationToken cancellationToken)
    {
        await AuditWriter.WriteInSessionAsync(session, new AuditWriteRequest(
            TenantId: customerId,
            ProviderId: null,
            ActorSubject: subject,
            Action: "site.create.idempotency-conflict",
            ResourceType: "site",
            ResourceId: resourceId,
            Outcome: "denied",
            CorrelationId: correlationId,
            Metadata: new Dictionary<string, object?>
            {
                ["operation"] = "site.create",
                ["reason"] = reason
            }), cancellationToken);
        await session.CommitAsync(cancellationToken);
        return new CreateSiteOperationResult(CreateSiteDisposition.Conflict, null);
    }

    public async Task<IReadOnlyList<MembershipSummary>> ListMembershipsAsync(string subject, Guid customerId, CancellationToken cancellationToken)
    {
        await using var session = await OpenCustomerReadSessionAsync(subject, customerId, cancellationToken);
        const string sql = """
            SELECT m.id, u.id, u.display_name, u.email, m.is_active,
                   array_agg(r.role_key ORDER BY r.role_key), m.created_at, m.removed_at
            FROM nk.memberships m
            JOIN nk.user_identities u ON u.id = m.user_identity_id
            JOIN nk.role_assignments r ON r.membership_id = m.id
            WHERE m.tenant_id = @tenant_id
            GROUP BY m.id, u.id, u.display_name, u.email, m.is_active, m.created_at, m.removed_at
            ORDER BY u.display_name
            """;
        await using var command = new NpgsqlCommand(sql, session.Connection, session.Transaction);
        command.Parameters.AddWithValue("tenant_id", customerId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var results = new List<MembershipSummary>();
        while (await reader.ReadAsync(cancellationToken))
        {
            results.Add(new MembershipSummary(
                reader.GetGuid(0),
                reader.GetGuid(1),
                reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.GetBoolean(4),
                reader.GetFieldValue<string[]>(5),
                reader.GetDateTime(6),
                reader.IsDBNull(7) ? null : reader.GetDateTime(7)));
        }

        return results;
    }

    public async Task<RemoveMembershipOperationResult> RemoveMembershipAsync(
        string subject,
        Guid customerId,
        Guid membershipId,
        string idempotencyKey,
        string correlationId,
        CancellationToken cancellationToken)
    {
        await using var session = await sessions.OpenAsync(new DatabaseScope(
            DatabaseRole.Application,
            subject,
            TenantId: customerId,
            CorrelationId: correlationId), cancellationToken);
        const string operation = "membership.remove";
        await IdempotencyStore.AcquireTenantQuotaLockAsync(session, customerId, cancellationToken);
        await IdempotencyStore.AcquireKeyLockAsync(session, customerId, idempotencyKey, cancellationToken);
        var existingBinding = await IdempotencyStore.ReadForTenantAsync(
            session, customerId, idempotencyKey, cancellationToken);

        const string targetSql = """
            SELECT user_identity_id, is_active
            FROM nk.memberships
            WHERE id = @membership_id AND tenant_id = @tenant_id
            FOR UPDATE
            """;
        Guid? userIdentityId = null;
        var targetIsActive = false;
        await using (var targetCommand = new NpgsqlCommand(targetSql, session.Connection, session.Transaction))
        {
            targetCommand.Parameters.AddWithValue("membership_id", membershipId);
            targetCommand.Parameters.AddWithValue("tenant_id", customerId);
            await using var reader = await targetCommand.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                userIdentityId = reader.GetGuid(0);
                targetIsActive = reader.GetBoolean(1);
            }
        }

        var canonicalRequest = MembershipRemovalCanonicalizer.Canonicalize(membershipId, userIdentityId);
        if (existingBinding is not null)
        {
            var bindingMatches = string.Equals(existingBinding.Operation, operation, StringComparison.Ordinal) &&
                string.Equals(existingBinding.ActorSubject, subject, StringComparison.Ordinal) &&
                string.Equals(existingBinding.RequestDigest, canonicalRequest.RequestDigest, StringComparison.Ordinal) &&
                existingBinding.ResponseResourceId == membershipId &&
                existingBinding.ResultCode is "membership.removed" or "membership.remove.noop";
            if (!bindingMatches)
            {
                return await CommitMembershipConflictAsync(
                    session, customerId, subject, membershipId, correlationId,
                    "request_binding_mismatch", cancellationToken);
            }

            await AuditWriter.WriteInSessionAsync(session, new AuditWriteRequest(
                TenantId: customerId,
                ProviderId: null,
                ActorSubject: subject,
                Action: "membership.remove.replayed",
                ResourceType: "membership",
                ResourceId: membershipId,
                Outcome: "success",
                CorrelationId: correlationId,
                Metadata: new Dictionary<string, object?>
                {
                    ["originalResult"] = existingBinding.ResultCode
                }), cancellationToken);
            await session.CommitAsync(cancellationToken);
            return new RemoveMembershipOperationResult(RemoveMembershipDisposition.Replayed);
        }

        if (idempotencyKey.Length < 32)
        {
            return new RemoveMembershipOperationResult(RemoveMembershipDisposition.LowEntropyRejected);
        }

        if (!await IdempotencyStore.HasCapacityAsync(
            session, customerId, idempotencyOptions.MaxRecordsPerTenant, cancellationToken))
        {
            await AuditWriter.WriteInSessionAsync(session, new AuditWriteRequest(
                TenantId: customerId,
                ProviderId: null,
                ActorSubject: subject,
                Action: "membership.remove.capacity-exceeded",
                ResourceType: "membership",
                ResourceId: membershipId,
                Outcome: "denied",
                CorrelationId: correlationId,
                Metadata: new Dictionary<string, object?>
                {
                    ["operation"] = operation,
                    ["reason"] = "tenant_idempotency_capacity"
                }), cancellationToken);
            await session.CommitAsync(cancellationToken);
            return new RemoveMembershipOperationResult(RemoveMembershipDisposition.CapacityExceeded);
        }

        var resultCode = targetIsActive ? "membership.removed" : "membership.remove.noop";
        var claimed = await IdempotencyStore.TryInsertAsync(
            session,
            idempotencyKey,
            new IdempotencyBinding(
                customerId,
                operation,
                subject,
                canonicalRequest.RequestDigest,
                membershipId,
                resultCode),
            cancellationToken);
        if (!claimed)
        {
            return await CommitMembershipConflictAsync(
                session, customerId, subject, membershipId, correlationId,
                "binding_scope_mismatch", cancellationToken);
        }

        if (targetIsActive)
        {
            const string updateSql = """
                UPDATE nk.memberships
                SET is_active = false, removed_at = clock_timestamp()
                WHERE id = @membership_id AND tenant_id = @tenant_id AND is_active
                """;
            await using var updateCommand = new NpgsqlCommand(updateSql, session.Connection, session.Transaction);
            updateCommand.Parameters.AddWithValue("membership_id", membershipId);
            updateCommand.Parameters.AddWithValue("tenant_id", customerId);
            if (await updateCommand.ExecuteNonQueryAsync(cancellationToken) != 1)
            {
                throw new InvalidOperationException("The locked active membership could not be removed.");
            }
        }

        await AuditWriter.WriteInSessionAsync(session, new AuditWriteRequest(
            TenantId: customerId,
            ProviderId: null,
            ActorSubject: subject,
            Action: resultCode,
            ResourceType: "membership",
            ResourceId: membershipId,
            Outcome: "success",
            CorrelationId: correlationId,
            Metadata: new Dictionary<string, object?>()), cancellationToken);

        await session.CommitAsync(cancellationToken);
        return new RemoveMembershipOperationResult(
            targetIsActive ? RemoveMembershipDisposition.Removed : RemoveMembershipDisposition.NoOp);
    }

    private static async Task<RemoveMembershipOperationResult> CommitMembershipConflictAsync(
        DatabaseSession session,
        Guid customerId,
        string subject,
        Guid membershipId,
        string correlationId,
        string reason,
        CancellationToken cancellationToken)
    {
        await AuditWriter.WriteInSessionAsync(session, new AuditWriteRequest(
            TenantId: customerId,
            ProviderId: null,
            ActorSubject: subject,
            Action: "membership.remove.idempotency-conflict",
            ResourceType: "membership",
            ResourceId: membershipId,
            Outcome: "denied",
            CorrelationId: correlationId,
            Metadata: new Dictionary<string, object?>
            {
                ["operation"] = "membership.remove",
                ["reason"] = reason
            }), cancellationToken);
        await session.CommitAsync(cancellationToken);
        return new RemoveMembershipOperationResult(RemoveMembershipDisposition.Conflict);
    }

    public async Task<IReadOnlyList<AuditEventSummary>> ListAuditEventsAsync(string subject, Guid customerId, CancellationToken cancellationToken)
    {
        await using var session = await OpenCustomerReadSessionAsync(subject, customerId, cancellationToken);
        const string sql = """
            SELECT id, occurred_at, actor_subject, action, resource_type, resource_id,
                   outcome, correlation_id, metadata::text, integrity_hash
            FROM nk.audit_events
            WHERE tenant_id = @tenant_id
            ORDER BY occurred_at DESC
            LIMIT 200
            """;
        await using var command = new NpgsqlCommand(sql, session.Connection, session.Transaction);
        command.Parameters.AddWithValue("tenant_id", customerId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var results = new List<AuditEventSummary>();
        while (await reader.ReadAsync(cancellationToken))
        {
            var metadata = JsonSerializer.Deserialize<Dictionary<string, object?>>(reader.GetString(8)) ?? [];
            results.Add(new AuditEventSummary(
                reader.GetGuid(0), reader.GetDateTime(1), reader.GetString(2), reader.GetString(3), reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetGuid(5), reader.GetString(6), reader.GetString(7), metadata, reader.GetString(9)));
        }

        return results;
    }

    private async Task<DatabaseSession> OpenCustomerReadSessionAsync(
        string subject,
        Guid customerId,
        CancellationToken cancellationToken)
    {
        var role = await access.IsPlatformAdministratorAsync(subject, cancellationToken)
            ? DatabaseRole.Platform
            : DatabaseRole.Application;
        return await sessions.OpenAsync(new DatabaseScope(role, subject, TenantId: customerId), cancellationToken);
    }
}
