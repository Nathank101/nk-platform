using System.Net;
using System.Net.Http.Json;
using NkPlatform.ControlApi.Api;
using NkPlatform.ControlApi.Middleware;

namespace NkPlatform.ControlApi.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class MembershipIdempotencySecurityTests(PostgresFixture database)
{
    [Fact]
    public async Task Matching_retry_returns_original_removal_result_and_audits_once()
    {
        var target = await database.CreateDedicatedCustomerMembershipAsync("alder-finch");
        var key = NewKey();
        var removalCorrelationId = $"membership-remove-{Guid.NewGuid():N}";
        var replayCorrelationId = $"membership-replay-{Guid.NewGuid():N}";

        using var firstClient = CreateClient("alder-admin", key, removalCorrelationId);
        using var first = await RemoveAsync(firstClient, target.CustomerId, target.MembershipId);
        using var replayClient = CreateClient("alder-admin", key, replayCorrelationId);
        using var replay = await RemoveAsync(replayClient, target.CustomerId, target.MembershipId);

        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, replay.StatusCode);
        Assert.Equal(1, await database.DomainAuditEventCountAsync("membership.removed", target.MembershipId));
        Assert.Equal(1, await database.DomainAuditEventCountAsync("membership.remove.replayed", target.MembershipId));
        AssertMembershipAudit(
            Assert.Single(await database.AuditEventsByCorrelationAsync(removalCorrelationId)),
            target.CustomerId,
            target.MembershipId,
            "alder-admin",
            "membership.removed",
            "success",
            removalCorrelationId);
        AssertMembershipAudit(
            Assert.Single(await database.AuditEventsByCorrelationAsync(replayCorrelationId)),
            target.CustomerId,
            target.MembershipId,
            "alder-admin",
            "membership.remove.replayed",
            "success",
            replayCorrelationId);
    }

    [Fact]
    public async Task First_use_noop_is_stable_and_replays_as_noop()
    {
        var alder = await database.CustomerIdAsync("alder-finch");
        var missingMembership = Guid.NewGuid();
        var key = NewKey();
        var noopCorrelationId = $"membership-noop-{Guid.NewGuid():N}";
        var replayCorrelationId = $"membership-noop-replay-{Guid.NewGuid():N}";

        using var firstClient = CreateClient("alder-admin", key, noopCorrelationId);
        using var first = await RemoveAsync(firstClient, alder, missingMembership);
        using var replayClient = CreateClient("alder-admin", key, replayCorrelationId);
        using var replay = await RemoveAsync(replayClient, alder, missingMembership);

        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, replay.StatusCode);
        Assert.Equal(1, await database.DomainAuditEventCountAsync("membership.remove.noop", missingMembership));
        Assert.Equal(1, await database.DomainAuditEventCountAsync("membership.remove.replayed", missingMembership));
        AssertMembershipAudit(
            Assert.Single(await database.AuditEventsByCorrelationAsync(noopCorrelationId)),
            alder,
            missingMembership,
            "alder-admin",
            "membership.remove.noop",
            "success",
            noopCorrelationId);
        AssertMembershipAudit(
            Assert.Single(await database.AuditEventsByCorrelationAsync(replayCorrelationId)),
            alder,
            missingMembership,
            "alder-admin",
            "membership.remove.replayed",
            "success",
            replayCorrelationId);
    }

    [Fact]
    public async Task Target_substitution_returns_sanitized_conflict_and_is_audited()
    {
        var firstTarget = await database.CreateDedicatedCustomerMembershipAsync("alder-finch");
        var secondTarget = await database.CreateDedicatedCustomerMembershipAsync("alder-finch");
        var key = NewKey();
        using var firstClient = CreateClient("alder-admin", key);
        using var first = await RemoveAsync(firstClient, firstTarget.CustomerId, firstTarget.MembershipId);
        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);

        var correlationId = $"membership-target-conflict-{Guid.NewGuid():N}";
        using var conflictClient = CreateClient("alder-admin", key, correlationId);
        using var conflict = await RemoveAsync(conflictClient, secondTarget.CustomerId, secondTarget.MembershipId);
        var body = await conflict.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.DoesNotContain(key, body, StringComparison.Ordinal);
        Assert.DoesNotContain(firstTarget.UserIdentityId.ToString(), body, StringComparison.OrdinalIgnoreCase);
        var auditEvent = Assert.Single(await database.AuditEventsByCorrelationAsync(correlationId));
        Assert.Equal(secondTarget.CustomerId, auditEvent.TenantId);
        Assert.Equal("alder-admin", auditEvent.ActorSubject);
        Assert.Equal("membership.remove.idempotency-conflict", auditEvent.Action);
        Assert.Equal("membership", auditEvent.ResourceType);
        Assert.Equal(secondTarget.MembershipId, auditEvent.ResourceId);
        Assert.Equal("denied", auditEvent.Outcome);
        Assert.Equal(correlationId, auditEvent.CorrelationId);
        Assert.DoesNotContain(key, auditEvent.Metadata, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Actor_substitution_returns_conflict()
    {
        var target = await database.CreateDedicatedCustomerMembershipAsync("alder-finch");
        var key = NewKey();
        using var firstClient = CreateClient("alder-admin", key);
        using var first = await RemoveAsync(firstClient, target.CustomerId, target.MembershipId);
        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);

        using var conflictClient = CreateClient("northstar-admin", key);
        using var conflict = await RemoveAsync(conflictClient, target.CustomerId, target.MembershipId);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
    }

    [Fact]
    public async Task Same_key_in_different_tenants_has_independent_membership_bindings()
    {
        var alder = await database.CustomerIdAsync("alder-finch");
        var brightwell = await database.CustomerIdAsync("brightwell");
        var key = NewKey();
        var firstMembership = Guid.NewGuid();
        using var firstClient = CreateClient("alder-admin", key);
        using var first = await RemoveAsync(firstClient, alder, firstMembership);
        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);

        var secondMembership = Guid.NewGuid();
        using var secondClient = CreateClient("harbour-admin", key);
        using var second = await RemoveAsync(secondClient, brightwell, secondMembership);

        Assert.Equal(HttpStatusCode.NoContent, second.StatusCode);
        Assert.Equal(1, await database.DomainAuditEventCountAsync("membership.remove.noop", firstMembership));
        Assert.Equal(1, await database.DomainAuditEventCountAsync("membership.remove.noop", secondMembership));
    }

    [Fact]
    public async Task Operation_substitution_returns_conflict_and_does_not_remove_membership()
    {
        var target = await database.CreateDedicatedCustomerMembershipAsync("alder-finch");
        var key = NewKey();
        using var siteClient = CreateClient("alder-admin", key);
        using var site = await siteClient.PostAsJsonAsync(
            $"/api/v1/customers/{target.CustomerId}/sites",
            new CreateSiteRequest("Operation-bound site", "Europe/London"));
        Assert.Equal(HttpStatusCode.Created, site.StatusCode);

        var correlationId = $"membership-operation-conflict-{Guid.NewGuid():N}";
        using var removalClient = CreateClient("alder-admin", key, correlationId);
        using var removal = await RemoveAsync(removalClient, target.CustomerId, target.MembershipId);

        Assert.Equal(HttpStatusCode.Conflict, removal.StatusCode);
        AssertMembershipAudit(
            Assert.Single(await database.AuditEventsByCorrelationAsync(correlationId)),
            target.CustomerId,
            target.MembershipId,
            "alder-admin",
            "membership.remove.idempotency-conflict",
            "denied",
            correlationId);
        using var targetClient = CreateClient(target.Subject, NewKey());
        using var access = await targetClient.GetAsync($"/api/v1/customers/{target.CustomerId}/sites");
        Assert.Equal(HttpStatusCode.OK, access.StatusCode);
    }

    [Fact]
    public async Task Reverse_operation_substitution_never_labels_membership_as_site()
    {
        var alder = await database.CustomerIdAsync("alder-finch");
        var membershipId = Guid.NewGuid();
        var key = NewKey();
        using var removalClient = CreateClient("alder-admin", key);
        using var removal = await RemoveAsync(removalClient, alder, membershipId);
        Assert.Equal(HttpStatusCode.NoContent, removal.StatusCode);

        var correlationId = $"site-operation-conflict-{Guid.NewGuid():N}";
        using var siteClient = CreateClient("alder-admin", key, correlationId);
        using var site = await siteClient.PostAsJsonAsync(
            $"/api/v1/customers/{alder}/sites",
            new CreateSiteRequest("Reverse operation-bound site", "Europe/London"));

        Assert.Equal(HttpStatusCode.Conflict, site.StatusCode);
        var auditEvent = Assert.Single(await database.AuditEventsByCorrelationAsync(correlationId));
        Assert.Equal(alder, auditEvent.TenantId);
        Assert.Equal("alder-admin", auditEvent.ActorSubject);
        Assert.Equal("site.create.idempotency-conflict", auditEvent.Action);
        Assert.Equal("site", auditEvent.ResourceType);
        Assert.Null(auditEvent.ResourceId);
        Assert.Equal("denied", auditEvent.Outcome);
        Assert.Equal(correlationId, auditEvent.CorrelationId);
        Assert.DoesNotContain(membershipId.ToString(), auditEvent.Metadata, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Denied_removal_audit_uses_requested_membership_resource_in_effective_tenant()
    {
        var target = await database.CreateDedicatedCustomerMembershipAsync("alder-finch");
        var correlationId = $"membership-denied-{Guid.NewGuid():N}";
        using var viewer = CreateClient("alder-viewer", NewKey(), correlationId);

        using var response = await RemoveAsync(viewer, target.CustomerId, target.MembershipId);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        AssertMembershipAudit(
            Assert.Single(await database.AuditEventsByCorrelationAsync(correlationId)),
            target.CustomerId,
            target.MembershipId,
            "alder-viewer",
            "membership.remove",
            "denied",
            correlationId);
    }

    [Fact]
    public async Task Concurrent_mismatched_first_use_cannot_remove_both_targets()
    {
        var firstTarget = await database.CreateDedicatedCustomerMembershipAsync("alder-finch");
        var secondTarget = await database.CreateDedicatedCustomerMembershipAsync("alder-finch");
        var key = NewKey();
        using var firstClient = CreateClient("alder-admin", key);
        using var secondClient = CreateClient("alder-admin", key);

        var responses = await Task.WhenAll(
            RemoveAsync(firstClient, firstTarget.CustomerId, firstTarget.MembershipId),
            RemoveAsync(secondClient, secondTarget.CustomerId, secondTarget.MembershipId));

        try
        {
            Assert.Single(responses, response => response.StatusCode == HttpStatusCode.NoContent);
            Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
            var removedCount = await database.DomainAuditEventCountAsync("membership.removed", firstTarget.MembershipId) +
                await database.DomainAuditEventCountAsync("membership.removed", secondTarget.MembershipId);
            Assert.Equal(1, removedCount);
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }

    private HttpClient CreateClient(string subject, string key, string? correlationId = null)
    {
        var client = database.Factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-NK-Dev-Subject", subject);
        client.DefaultRequestHeaders.Add("Idempotency-Key", key);
        if (correlationId is not null)
        {
            client.DefaultRequestHeaders.Add(CorrelationMiddleware.HeaderName, correlationId);
        }

        return client;
    }

    private static Task<HttpResponseMessage> RemoveAsync(
        HttpClient client,
        Guid customerId,
        Guid membershipId) =>
        client.DeleteAsync($"/api/v1/customers/{customerId}/memberships/{membershipId}");

    private static void AssertMembershipAudit(
        AuditEventDetails auditEvent,
        Guid tenantId,
        Guid membershipId,
        string actorSubject,
        string action,
        string outcome,
        string correlationId)
    {
        Assert.Equal(tenantId, auditEvent.TenantId);
        Assert.Equal(actorSubject, auditEvent.ActorSubject);
        Assert.Equal(action, auditEvent.Action);
        Assert.Equal("membership", auditEvent.ResourceType);
        Assert.Equal(membershipId, auditEvent.ResourceId);
        Assert.Equal(outcome, auditEvent.Outcome);
        Assert.Equal(correlationId, auditEvent.CorrelationId);
    }

    private static string NewKey() => $"membership-idempotency-{Guid.NewGuid():N}";
}
