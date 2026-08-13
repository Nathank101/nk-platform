using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NkPlatform.ControlApi.Api;
using NkPlatform.ControlApi.Data;
using NkPlatform.ControlApi.Middleware;

namespace NkPlatform.ControlApi.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class ApiSecurityTests(PostgresFixture database)
{
    [Fact]
    public async Task Unauthenticated_request_is_rejected()
    {
        using var client = database.Factory.CreateClient();
        var response = await client.GetAsync("/api/v1/context");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(1, await database.AuditEventCountAsync("anonymous", "denied"));
    }

    [Fact]
    public async Task Authorised_user_can_access_own_customer_but_not_another_tenant()
    {
        var alder = await database.CustomerIdAsync("alder-finch");
        var brightwell = await database.CustomerIdAsync("brightwell");
        using var client = CreateClient("northstar-admin");

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/v1/customers/{alder}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/customers/{brightwell}")).StatusCode);
    }

    [Fact]
    public async Task Route_tampering_and_forged_tenant_header_do_not_bypass_isolation()
    {
        var alder = await database.CustomerIdAsync("alder-finch");
        var brightwell = await database.CustomerIdAsync("brightwell");
        using var client = CreateClient("alder-admin");
        client.DefaultRequestHeaders.Add("X-Tenant-Id", alder.ToString());

        var response = await client.GetAsync($"/api/v1/customers/{brightwell}/sites");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Cross_tenant_create_is_rejected()
    {
        var brightwell = await database.CustomerIdAsync("brightwell");
        var correlationId = $"cross-tenant-denial-{Guid.NewGuid():N}";
        using var client = CreateClient("northstar-admin");
        client.DefaultRequestHeaders.Add("Idempotency-Key", $"test-{Guid.NewGuid():N}");
        client.DefaultRequestHeaders.Add(CorrelationMiddleware.HeaderName, correlationId);

        var response = await client.PostAsJsonAsync($"/api/v1/customers/{brightwell}/sites", new CreateSiteRequest("Forbidden site", "Europe/London"));
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var auditEvent = Assert.Single(await database.AuditEventsByCorrelationAsync(correlationId));
        Assert.Null(auditEvent.TenantId);
        Assert.Equal(brightwell, auditEvent.ResourceId);
        Assert.Equal("site.create", auditEvent.Action);
        Assert.Equal("denied", auditEvent.Outcome);
        Assert.Contains("\"effectiveScope\": \"unestablished\"", auditEvent.Metadata, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Authorised_administrator_can_create_site_with_atomic_domain_audit()
    {
        var alder = await database.CustomerIdAsync("alder-finch");
        using var client = CreateClient("alder-admin");
        var correlationId = $"site-create-{Guid.NewGuid():N}";
        client.DefaultRequestHeaders.Add("Idempotency-Key", $"test-{Guid.NewGuid():N}");
        client.DefaultRequestHeaders.Add(CorrelationMiddleware.HeaderName, correlationId);

        var response = await client.PostAsJsonAsync(
            $"/api/v1/customers/{alder}/sites",
            new CreateSiteRequest("Verified audit site", "Europe/London"));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var site = await response.Content.ReadFromJsonAsync<SiteSummary>();
        Assert.NotNull(site);
        Assert.Equal(1, await database.DomainAuditEventCountAsync("site.created", site.Id));
        Assert.Single(await database.AuditEventsByCorrelationAsync(correlationId));
    }

    [Fact]
    public async Task Viewer_cannot_perform_administrative_operation()
    {
        var alder = await database.CustomerIdAsync("alder-finch");
        var correlationId = $"own-tenant-denial-{Guid.NewGuid():N}";
        using var client = CreateClient("alder-viewer");
        client.DefaultRequestHeaders.Add("Idempotency-Key", $"test-{Guid.NewGuid():N}");
        client.DefaultRequestHeaders.Add(CorrelationMiddleware.HeaderName, correlationId);

        var response = await client.PostAsJsonAsync($"/api/v1/customers/{alder}/sites", new CreateSiteRequest("Viewer site", null));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var auditEvent = Assert.Single(await database.AuditEventsByCorrelationAsync(correlationId));
        Assert.Equal(alder, auditEvent.TenantId);
        Assert.Equal("alder-viewer", auditEvent.ActorSubject);
        Assert.Equal("site.create", auditEvent.Action);
        Assert.Equal("denied", auditEvent.Outcome);
        Assert.Contains("\"effectiveScope\": \"tenant\"", auditEvent.Metadata, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Missing_tenant_context_is_explicit_in_audit_metadata()
    {
        var correlationId = $"missing-scope-{Guid.NewGuid():N}";
        using var client = CreateClient("alder-viewer");
        client.DefaultRequestHeaders.Add(CorrelationMiddleware.HeaderName, correlationId);

        using var response = await client.GetAsync("/api/v1/context");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var auditEvent = Assert.Single(await database.AuditEventsByCorrelationAsync(correlationId));
        Assert.Null(auditEvent.TenantId);
        Assert.Null(auditEvent.ProviderId);
        Assert.Contains("\"effectiveScope\": \"unestablished\"", auditEvent.Metadata, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Platform_administrator_scope_is_explicit_and_not_falsely_tenant_attributed()
    {
        var alder = await database.CustomerIdAsync("alder-finch");
        var correlationId = $"platform-scope-{Guid.NewGuid():N}";
        using var client = CreateClient("platform-admin");
        client.DefaultRequestHeaders.Add(CorrelationMiddleware.HeaderName, correlationId);

        using var response = await client.GetAsync($"/api/v1/customers/{alder}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var auditEvent = Assert.Single(await database.AuditEventsByCorrelationAsync(correlationId));
        Assert.Null(auditEvent.TenantId);
        Assert.Equal(alder, auditEvent.ResourceId);
        Assert.Contains("\"effectiveScope\": \"platform\"", auditEvent.Metadata, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Platform_administrator_can_list_selected_customer_memberships_with_platform_audit_scope()
    {
        var alder = await database.CustomerIdAsync("alder-finch");
        var correlationId = $"platform-memberships-{Guid.NewGuid():N}";
        using var client = CreateClient("platform-admin");
        client.DefaultRequestHeaders.Add(CorrelationMiddleware.HeaderName, correlationId);

        using var response = await client.GetAsync($"/api/v1/customers/{alder}/memberships");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var memberships = await response.Content.ReadFromJsonAsync<MembershipSummary[]>();

        Assert.NotNull(memberships);
        Assert.NotEmpty(memberships);
        var auditEvent = Assert.Single(await database.AuditEventsByCorrelationAsync(correlationId));
        Assert.Null(auditEvent.TenantId);
        Assert.Null(auditEvent.ProviderId);
        Assert.Equal("memberships.read", auditEvent.Action);
        Assert.Equal(alder, auditEvent.ResourceId);
        Assert.Contains("\"effectiveScope\": \"platform\"", auditEvent.Metadata, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Customer_reader_can_list_own_memberships_but_cross_tenant_substitution_is_unestablished()
    {
        var alder = await database.CustomerIdAsync("alder-finch");
        var brightwell = await database.CustomerIdAsync("brightwell");
        using var client = CreateClient("alder-viewer");

        using var ownResponse = await client.GetAsync($"/api/v1/customers/{alder}/memberships");
        Assert.Equal(HttpStatusCode.OK, ownResponse.StatusCode);

        var correlationId = $"cross-tenant-memberships-{Guid.NewGuid():N}";
        client.DefaultRequestHeaders.Add(CorrelationMiddleware.HeaderName, correlationId);
        using var substitutedResponse = await client.GetAsync($"/api/v1/customers/{brightwell}/memberships");

        Assert.Equal(HttpStatusCode.NotFound, substitutedResponse.StatusCode);
        var auditEvent = Assert.Single(await database.AuditEventsByCorrelationAsync(correlationId));
        Assert.Null(auditEvent.TenantId);
        Assert.Null(auditEvent.ProviderId);
        Assert.Equal(brightwell, auditEvent.ResourceId);
        Assert.Contains("\"effectiveScope\": \"unestablished\"", auditEvent.Metadata, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Msp_technician_cannot_gain_platform_administrator_access()
    {
        using var client = CreateClient("northstar-tech");
        var response = await client.GetAsync("/api/v1/service-providers");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Removed_membership_immediately_loses_access()
    {
        var alder = await database.CustomerIdAsync("alder-finch");
        var membership = await database.MembershipIdAsync("alder-removal-viewer");
        using var admin = CreateClient("alder-admin");
        admin.DefaultRequestHeaders.Add("Idempotency-Key", $"test-{Guid.NewGuid():N}");

        Assert.Equal(HttpStatusCode.NoContent,
            (await admin.DeleteAsync($"/api/v1/customers/{alder}/memberships/{membership}")).StatusCode);

        using var viewer = CreateClient("alder-removal-viewer");
        Assert.Equal(HttpStatusCode.NotFound,
            (await viewer.GetAsync($"/api/v1/customers/{alder}/sites")).StatusCode);

        using var unaffectedViewer = CreateClient("alder-viewer");
        unaffectedViewer.DefaultRequestHeaders.Add("Idempotency-Key", $"test-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Forbidden,
            (await unaffectedViewer.PostAsJsonAsync(
                $"/api/v1/customers/{alder}/sites",
                new CreateSiteRequest("Viewer remains read-only", null))).StatusCode);
    }

    [Fact]
    public async Task Context_contains_only_server_authorised_scopes()
    {
        using var client = CreateClient("northstar-admin");
        var response = await client.GetAsync("/api/v1/context");
        response.EnsureSuccessStatusCode();
        var context = await response.Content.ReadFromJsonAsync<ActorContextResponse>();

        Assert.NotNull(context);
        Assert.DoesNotContain(context.Customers, customer => customer.Slug == "brightwell");
        Assert.Contains(context.Customers, customer => customer.Slug == "alder-finch");
    }

    [Fact]
    public async Task Protected_read_persists_one_complete_audit_event_with_correlation()
    {
        var alder = await database.CustomerIdAsync("alder-finch");
        var correlationId = $"protected-read-{Guid.NewGuid():N}";
        using var client = CreateClient("northstar-admin");
        client.DefaultRequestHeaders.Add(CorrelationMiddleware.HeaderName, correlationId);

        var response = await client.GetAsync($"/api/v1/customers/{alder}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var auditEvent = Assert.Single(await database.AuditEventsByCorrelationAsync(correlationId));
        Assert.Equal("northstar-admin", auditEvent.ActorSubject);
        Assert.Equal(alder, auditEvent.TenantId);
        Assert.Equal("customer.read", auditEvent.Action);
        Assert.Equal("customer", auditEvent.ResourceType);
        Assert.Equal(alder, auditEvent.ResourceId);
        Assert.Equal("success", auditEvent.Outcome);
        Assert.Equal(correlationId, auditEvent.CorrelationId);
        Assert.Contains("\"statusCode\": 200", auditEvent.Metadata, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Audit_failure_returns_sanitized_503_without_protected_content()
    {
        var alder = await database.CustomerIdAsync("alder-finch");
        var correlationId = $"audit-failure-{Guid.NewGuid():N}";
        var writer = new ControllableAuditWriter(
            failure: new InvalidOperationException("database-password-and-customer-detail"));
        using var factory = CreateFactory(writer);
        using var client = CreateClient(factory, "northstar-admin");
        client.DefaultRequestHeaders.Add(CorrelationMiddleware.HeaderName, correlationId);

        var response = await client.GetAsync($"/api/v1/customers/{alder}");
        var content = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(correlationId, response.Headers.GetValues(CorrelationMiddleware.HeaderName).Single());
        Assert.DoesNotContain("Alder & Finch", content, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("database-password", content, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(correlationId, content, StringComparison.Ordinal);
        Assert.Single(writer.Requests);
    }

    [Fact]
    public async Task Protected_response_waits_for_audit_persistence()
    {
        var alder = await database.CustomerIdAsync("alder-finch");
        var writer = new ControllableAuditWriter(block: true);
        using var factory = CreateFactory(writer);
        using var client = CreateClient(factory, "northstar-admin");

        var responseTask = client.GetAsync($"/api/v1/customers/{alder}");
        await writer.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Task.Delay(100);
        Assert.False(responseTask.IsCompleted);

        writer.Release.TrySetResult(true);
        using var response = await responseTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Single(writer.Requests);
    }

    [Fact]
    public async Task Request_cancellation_does_not_cancel_mandatory_audit_persistence()
    {
        var alder = await database.CustomerIdAsync("alder-finch");
        var writer = new ControllableAuditWriter(block: true);
        using var factory = CreateFactory(writer);
        using var client = CreateClient(factory, "northstar-admin");
        using var requestCancellation = new CancellationTokenSource();

        var responseTask = client.GetAsync($"/api/v1/customers/{alder}", requestCancellation.Token);
        await writer.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        requestCancellation.Cancel();
        await Task.Delay(100);
        Assert.False(writer.Completed.Task.IsCompleted);

        writer.Release.TrySetResult(true);
        await writer.Completed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => responseTask);
        Assert.Single(writer.Requests);
    }

    [Fact]
    public async Task Health_endpoint_does_not_depend_on_audit_persistence()
    {
        var writer = new ControllableAuditWriter(
            failure: new InvalidOperationException("audit store unavailable"));
        using var factory = CreateFactory(writer);
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(writer.Requests);
    }

    private HttpClient CreateClient(string subject)
    {
        var client = database.Factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-NK-Dev-Subject", subject);
        return client;
    }

    private WebApplicationFactory<Program> CreateFactory(IAuditWriter auditWriter) =>
        database.Factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IAuditWriter>();
                services.AddSingleton(auditWriter);
            }));

    private static HttpClient CreateClient(WebApplicationFactory<Program> factory, string subject)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-NK-Dev-Subject", subject);
        return client;
    }

    private sealed class ControllableAuditWriter(Exception? failure = null, bool block = false) : IAuditWriter
    {
        public ConcurrentQueue<AuditWriteRequest> Requests { get; } = new();
        public TaskCompletionSource<bool> Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> Completed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task WriteAsync(AuditWriteRequest request, CancellationToken cancellationToken)
        {
            Requests.Enqueue(request);
            Started.TrySetResult(true);
            try
            {
                if (block)
                {
                    await Release.Task.WaitAsync(cancellationToken);
                }

                if (failure is not null)
                {
                    throw failure;
                }
            }
            finally
            {
                Completed.TrySetResult(true);
            }
        }
    }
}
