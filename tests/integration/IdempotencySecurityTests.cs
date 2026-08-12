using System.Net;
using System.Net.Http.Json;
using NkPlatform.ControlApi.Api;
using NkPlatform.ControlApi.Middleware;

namespace NkPlatform.ControlApi.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class IdempotencySecurityTests(PostgresFixture database)
{
    [Fact]
    public async Task Same_key_and_same_canonical_request_returns_original_site()
    {
        var alder = await database.CustomerIdAsync("alder-finch");
        var key = NewKey();

        using var firstClient = CreateClient("alder-admin", key);
        using var firstResponse = await CreateSiteAsync(firstClient, alder, "Repeatable site", "Europe/London");
        Assert.Equal(HttpStatusCode.Created, firstResponse.StatusCode);
        var firstSite = await ReadSiteAsync(firstResponse);

        using var secondClient = CreateClient("alder-admin", key);
        using var secondResponse = await CreateSiteAsync(secondClient, alder, "Repeatable site", "Europe/London");
        Assert.Equal(HttpStatusCode.Created, secondResponse.StatusCode);
        var secondSite = await ReadSiteAsync(secondResponse);

        Assert.Equal(firstSite, secondSite);
        Assert.Equal(1, await database.DomainAuditEventCountAsync("site.created", firstSite.Id));
        Assert.Equal(1, await database.DomainAuditEventCountAsync("site.create.replayed", firstSite.Id));
    }

    [Fact]
    public async Task Same_key_with_different_name_returns_conflict_and_is_audited()
    {
        var alder = await database.CustomerIdAsync("alder-finch");
        var key = NewKey();

        using var firstClient = CreateClient("alder-admin", key);
        using var firstResponse = await CreateSiteAsync(firstClient, alder, "Original site", "Europe/London");
        var originalSite = await ReadSiteAsync(firstResponse);

        var correlationId = $"idempotency-conflict-{Guid.NewGuid():N}";
        using var conflictClient = CreateClient("alder-admin", key, correlationId);
        using var conflictResponse = await CreateSiteAsync(conflictClient, alder, "Substituted site", "Europe/London");
        var responseBody = await conflictResponse.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Conflict, conflictResponse.StatusCode);
        Assert.DoesNotContain("Original site", responseBody, StringComparison.Ordinal);
        Assert.DoesNotContain("Substituted site", responseBody, StringComparison.Ordinal);
        Assert.DoesNotContain(key, responseBody, StringComparison.Ordinal);

        var auditEvent = Assert.Single(await database.AuditEventsByCorrelationAsync(correlationId));
        Assert.Equal("alder-admin", auditEvent.ActorSubject);
        Assert.Equal(alder, auditEvent.TenantId);
        Assert.Equal("site.create.idempotency-conflict", auditEvent.Action);
        Assert.Equal("site", auditEvent.ResourceType);
        Assert.Equal(originalSite.Id, auditEvent.ResourceId);
        Assert.Equal("denied", auditEvent.Outcome);
        Assert.Equal(correlationId, auditEvent.CorrelationId);
        Assert.Contains("request_binding_mismatch", auditEvent.Metadata, StringComparison.Ordinal);
        Assert.DoesNotContain(key, auditEvent.Metadata, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Same_key_with_different_time_zone_returns_conflict()
    {
        var alder = await database.CustomerIdAsync("alder-finch");
        var key = NewKey();

        using var firstClient = CreateClient("alder-admin", key);
        using var firstResponse = await CreateSiteAsync(firstClient, alder, "Time-zone-bound site", "Europe/London");
        Assert.Equal(HttpStatusCode.Created, firstResponse.StatusCode);

        using var conflictClient = CreateClient("alder-admin", key);
        using var conflictResponse = await CreateSiteAsync(conflictClient, alder, "Time-zone-bound site", "Europe/Paris");
        Assert.Equal(HttpStatusCode.Conflict, conflictResponse.StatusCode);
    }

    [Fact]
    public async Task Equivalent_validated_content_has_one_canonical_binding()
    {
        var alder = await database.CustomerIdAsync("alder-finch");
        var key = NewKey();

        using var firstClient = CreateClient("alder-admin", key);
        using var firstResponse = await CreateSiteAsync(firstClient, alder, "  Canonical site  ", null);
        var firstSite = await ReadSiteAsync(firstResponse);

        using var secondClient = CreateClient("alder-admin", key);
        using var secondResponse = await CreateSiteAsync(secondClient, alder, "Canonical site", " Europe/London ");
        var secondSite = await ReadSiteAsync(secondResponse);

        Assert.Equal(HttpStatusCode.Created, secondResponse.StatusCode);
        Assert.Equal(firstSite, secondSite);
        Assert.Equal("Canonical site", secondSite.Name);
        Assert.Equal("Europe/London", secondSite.TimeZone);
    }

    [Fact]
    public async Task Same_key_in_different_authorised_tenants_is_rejected_without_exposing_the_original_result()
    {
        var alder = await database.CustomerIdAsync("alder-finch");
        var brightwell = await database.CustomerIdAsync("brightwell");
        var key = NewKey();

        using var alderClient = CreateClient("alder-admin", key);
        using var alderResponse = await CreateSiteAsync(alderClient, alder, "Tenant-local site", "Europe/London");
        var alderSite = await ReadSiteAsync(alderResponse);

        using var brightwellClient = CreateClient("harbour-admin", key);
        using var brightwellResponse = await CreateSiteAsync(brightwellClient, brightwell, "Tenant-local site", "Europe/London");
        var responseBody = await brightwellResponse.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Created, alderResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, brightwellResponse.StatusCode);
        Assert.Equal(alder, alderSite.CustomerId);
        Assert.DoesNotContain(alderSite.Id.ToString(), responseBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Tenant-local site", responseBody, StringComparison.Ordinal);
        Assert.DoesNotContain(key, responseBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Same_key_in_same_tenant_is_bound_to_the_authenticated_identity()
    {
        var alder = await database.CustomerIdAsync("alder-finch");
        var key = NewKey();

        using var customerAdmin = CreateClient("alder-admin", key);
        using var firstResponse = await CreateSiteAsync(customerAdmin, alder, "Actor-bound site", "Europe/London");
        Assert.Equal(HttpStatusCode.Created, firstResponse.StatusCode);

        using var providerAdmin = CreateClient("northstar-admin", key);
        using var secondResponse = await CreateSiteAsync(providerAdmin, alder, "Actor-bound site", "Europe/London");
        Assert.Equal(HttpStatusCode.Conflict, secondResponse.StatusCode);
    }

    [Fact]
    public async Task Concurrent_mismatched_first_use_cannot_both_succeed()
    {
        var alder = await database.CustomerIdAsync("alder-finch");
        var key = NewKey();
        using var firstClient = CreateClient("alder-admin", key);
        using var secondClient = CreateClient("alder-admin", key);

        var responses = await Task.WhenAll(
            CreateSiteAsync(firstClient, alder, "Concurrent request A", "Europe/London"),
            CreateSiteAsync(secondClient, alder, "Concurrent request B", "Europe/London"));

        try
        {
            Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Created);
            Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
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

    private static Task<HttpResponseMessage> CreateSiteAsync(
        HttpClient client,
        Guid customerId,
        string name,
        string? timeZone) =>
        client.PostAsJsonAsync($"/api/v1/customers/{customerId}/sites", new CreateSiteRequest(name, timeZone));

    private static async Task<SiteSummary> ReadSiteAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<SiteSummary>()
            ?? throw new InvalidOperationException("Site response was empty.");
    }

    private static string NewKey() => $"idempotency-test-{Guid.NewGuid():N}";
}
