using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using NkPlatform.ControlApi.Authentication;
using NkPlatform.ControlApi.Data;
using NkPlatform.ControlApi.Middleware;

namespace NkPlatform.ControlApi.Api;

public static partial class ControlPlaneEndpoints
{
    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]{7,127}$", RegexOptions.CultureInvariant)]
    private static partial Regex IdempotencyKeyPattern();

    public static IEndpointRouteBuilder MapControlPlaneEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var api = endpoints.MapGroup("/api/v1")
            .RequireAuthorization()
            .AddEndpointFilter<SecurityAuditEndpointFilter>()
            .WithTags("Control plane");

        api.MapGet("/context", GetContextAsync)
            .WithMetadata(new SecurityAuditMetadata("actor-context.read", "actor_context"))
            .WithName("GetActorContext")
            .WithSummary("Returns the authenticated identity and server-authorized scopes.");

        api.MapGet("/service-providers", ListServiceProvidersAsync)
            .RequireAuthorization(Policies.PlatformAdministrator)
            .WithMetadata(new SecurityAuditMetadata("service-providers.read", "service_provider"))
            .WithName("ListServiceProviders");

        api.MapGet("/providers/{providerId:guid}/customers", ListCustomersAsync)
            .WithMetadata(new SecurityAuditMetadata("provider-customers.read", "service_provider", "providerId"))
            .WithName("ListProviderCustomers");

        api.MapGet("/customers/{customerId:guid}", GetCustomerAsync)
            .WithMetadata(new SecurityAuditMetadata("customer.read", "customer", "customerId"))
            .WithName("GetCustomer");

        api.MapGet("/customers/{customerId:guid}/sites", ListSitesAsync)
            .WithMetadata(new SecurityAuditMetadata("sites.read", "customer", "customerId"))
            .WithName("ListSites");

        api.MapPost("/customers/{customerId:guid}/sites", CreateSiteAsync)
            .WithMetadata(new SecurityAuditMetadata("site.create", "customer", "customerId", TransactionalSuccess: true))
            .WithName("CreateSite");

        api.MapGet("/customers/{customerId:guid}/memberships", ListMembershipsAsync)
            .WithMetadata(new SecurityAuditMetadata("memberships.read", "customer", "customerId"))
            .WithName("ListMemberships");

        api.MapDelete("/customers/{customerId:guid}/memberships/{membershipId:guid}", RemoveMembershipAsync)
            .WithMetadata(new SecurityAuditMetadata("membership.remove", "membership", "membershipId", TransactionalSuccess: true))
            .WithName("RemoveMembership");

        api.MapGet("/customers/{customerId:guid}/audit-events", ListAuditEventsAsync)
            .WithMetadata(new SecurityAuditMetadata("audit-events.read", "customer", "customerId"))
            .WithName("ListAuditEvents");

        return endpoints;
    }

    private static async Task<IResult> GetContextAsync(
        HttpRequest httpRequest,
        ClaimsPrincipal principal,
        AccessService access,
        CancellationToken cancellationToken)
    {
        var subject = GetSubject(principal);
        var context = await access.GetActorContextAsync(subject, cancellationToken);
        if (context?.IsPlatformAdministrator == true)
        {
            SecurityAuditScope.EstablishPlatform(httpRequest.HttpContext);
        }

        return context is null ? Results.Forbid() : Results.Ok(context);
    }

    private static async Task<IResult> ListServiceProvidersAsync(
        HttpRequest httpRequest,
        ClaimsPrincipal principal,
        ControlPlaneRepository repository,
        CancellationToken cancellationToken)
    {
        SecurityAuditScope.EstablishPlatform(httpRequest.HttpContext);
        return Results.Ok(await repository.ListServiceProvidersAsync(GetSubject(principal), cancellationToken));
    }

    private static async Task<IResult> ListCustomersAsync(
        Guid providerId,
        HttpRequest httpRequest,
        ClaimsPrincipal principal,
        AccessService access,
        ControlPlaneRepository repository,
        CancellationToken cancellationToken)
    {
        var subject = GetSubject(principal);
        var roles = await access.GetProviderRolesAsync(subject, providerId, cancellationToken);
        if (!roles.Overlaps(RoleKeys.ProviderReaders))
        {
            return Results.NotFound();
        }

        SecurityAuditScope.EstablishProvider(httpRequest.HttpContext, providerId);
        return Results.Ok(await repository.ListCustomersAsync(subject, providerId, cancellationToken));
    }

    private static async Task<IResult> GetCustomerAsync(
        Guid customerId,
        HttpRequest httpRequest,
        ClaimsPrincipal principal,
        AccessService access,
        ControlPlaneRepository repository,
        CancellationToken cancellationToken)
    {
        var subject = GetSubject(principal);
        var accessScope = await GetCustomerReadScopeAsync(access, subject, customerId, cancellationToken);
        if (accessScope == CustomerReadScope.None)
        {
            return Results.NotFound();
        }

        EstablishCustomerReadAuditScope(httpRequest.HttpContext, customerId, accessScope);
        var customer = await repository.GetCustomerAsync(subject, customerId, cancellationToken);
        return customer is null ? Results.NotFound() : Results.Ok(customer);
    }

    private static async Task<IResult> ListSitesAsync(
        Guid customerId,
        HttpRequest httpRequest,
        ClaimsPrincipal principal,
        AccessService access,
        ControlPlaneRepository repository,
        CancellationToken cancellationToken)
    {
        var subject = GetSubject(principal);
        var accessScope = await GetCustomerReadScopeAsync(access, subject, customerId, cancellationToken);
        if (accessScope == CustomerReadScope.None)
        {
            return Results.NotFound();
        }

        EstablishCustomerReadAuditScope(httpRequest.HttpContext, customerId, accessScope);
        return Results.Ok(await repository.ListSitesAsync(subject, customerId, cancellationToken));
    }

    private static async Task<IResult> CreateSiteAsync(
        Guid customerId,
        CreateSiteRequest request,
        HttpRequest httpRequest,
        ClaimsPrincipal principal,
        AccessService access,
        ControlPlaneRepository repository,
        CancellationToken cancellationToken)
    {
        var subject = GetSubject(principal);
        var roles = await access.GetCustomerRolesAsync(subject, customerId, cancellationToken);
        if (roles.Count > 0)
        {
            SecurityAuditScope.EstablishTenant(httpRequest.HttpContext, customerId);
        }

        if (!roles.Overlaps(RoleKeys.CustomerManagers))
        {
            return roles.Count == 0 ? Results.NotFound() : Results.Forbid();
        }

        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["name"] = ["Name is required and must be 200 characters or fewer."],
                ["timeZone"] = ["Time zone must be 100 characters or fewer."]
            });
        }

        var canonicalRequest = SiteCreateCanonicalizer.Canonicalize(request);
        if (canonicalRequest.Name.Length > 200 || canonicalRequest.TimeZone.Length > 100)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["name"] = ["Name is required and must be 200 characters or fewer."],
                ["timeZone"] = ["Time zone must be 100 characters or fewer."]
            });
        }

        var idempotencyKey = httpRequest.Headers["Idempotency-Key"].FirstOrDefault();
        if (idempotencyKey is null || !IdempotencyKeyPattern().IsMatch(idempotencyKey))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["Idempotency-Key"] = ["A syntactically valid 8-128 character Idempotency-Key header is required; new keys must contain 32-128 characters."]
            });
        }

        var operation = await repository.CreateSiteAsync(
            subject,
            customerId,
            canonicalRequest,
            idempotencyKey,
            httpRequest.HttpContext.TraceIdentifier,
            cancellationToken);
        if (operation.Disposition == CreateSiteDisposition.Conflict)
        {
            SecurityAuditMiddleware.MarkHandled(httpRequest.HttpContext);
            return Results.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Idempotency conflict",
                detail: "The supplied idempotency key is already bound to a different request.",
                extensions: new Dictionary<string, object?>
                {
                    ["code"] = "idempotency_conflict",
                    ["correlationId"] = httpRequest.HttpContext.TraceIdentifier
                });
        }
        if (operation.Disposition == CreateSiteDisposition.LowEntropyRejected)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["Idempotency-Key"] = ["New idempotency keys must contain 32-128 allow-listed characters."]
            });
        }
        if (operation.Disposition == CreateSiteDisposition.CapacityExceeded)
        {
            SecurityAuditMiddleware.MarkHandled(httpRequest.HttpContext);
            return Results.Problem(
                statusCode: StatusCodes.Status429TooManyRequests,
                title: "Idempotency capacity exceeded",
                detail: "This tenant cannot accept another distinct idempotent mutation until capacity is released.",
                extensions: new Dictionary<string, object?>
                {
                    ["code"] = "idempotency_capacity_exceeded",
                    ["correlationId"] = httpRequest.HttpContext.TraceIdentifier
                });
        }

        var site = operation.Site ?? throw new InvalidOperationException("Successful site creation returned no site.");
        return Results.Created($"/api/v1/customers/{customerId}/sites/{site.Id}", site);
    }

    private static async Task<IResult> ListMembershipsAsync(
        Guid customerId,
        HttpRequest httpRequest,
        ClaimsPrincipal principal,
        AccessService access,
        ControlPlaneRepository repository,
        CancellationToken cancellationToken)
    {
        var subject = GetSubject(principal);
        var accessScope = await GetCustomerReadScopeAsync(access, subject, customerId, cancellationToken);
        if (accessScope == CustomerReadScope.None)
        {
            return Results.NotFound();
        }

        EstablishCustomerReadAuditScope(httpRequest.HttpContext, customerId, accessScope);
        return Results.Ok(await repository.ListMembershipsAsync(subject, customerId, cancellationToken));
    }

    private static async Task<IResult> RemoveMembershipAsync(
        Guid customerId,
        Guid membershipId,
        HttpRequest httpRequest,
        ClaimsPrincipal principal,
        AccessService access,
        ControlPlaneRepository repository,
        CancellationToken cancellationToken)
    {
        var subject = GetSubject(principal);
        var roles = await access.GetCustomerRolesAsync(subject, customerId, cancellationToken);
        if (roles.Count > 0)
        {
            SecurityAuditScope.EstablishTenant(httpRequest.HttpContext, customerId);
        }

        if (!roles.Overlaps(RoleKeys.CustomerManagers))
        {
            return roles.Count == 0 ? Results.NotFound() : Results.Forbid();
        }

        var idempotencyKey = httpRequest.Headers["Idempotency-Key"].FirstOrDefault();
        if (idempotencyKey is null || !IdempotencyKeyPattern().IsMatch(idempotencyKey))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["Idempotency-Key"] = ["A syntactically valid 8-128 character Idempotency-Key header is required; new keys must contain 32-128 characters."]
            });
        }

        var operation = await repository.RemoveMembershipAsync(
            subject,
            customerId,
            membershipId,
            idempotencyKey,
            httpRequest.HttpContext.TraceIdentifier,
            cancellationToken);
        if (operation.Disposition == RemoveMembershipDisposition.Conflict)
        {
            SecurityAuditMiddleware.MarkHandled(httpRequest.HttpContext);
            return Results.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Idempotency conflict",
                detail: "The supplied idempotency key is already bound to a different request.",
                extensions: new Dictionary<string, object?>
                {
                    ["code"] = "idempotency_conflict",
                    ["correlationId"] = httpRequest.HttpContext.TraceIdentifier
                });
        }
        if (operation.Disposition == RemoveMembershipDisposition.LowEntropyRejected)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["Idempotency-Key"] = ["New idempotency keys must contain 32-128 allow-listed characters."]
            });
        }
        if (operation.Disposition == RemoveMembershipDisposition.CapacityExceeded)
        {
            SecurityAuditMiddleware.MarkHandled(httpRequest.HttpContext);
            return Results.Problem(
                statusCode: StatusCodes.Status429TooManyRequests,
                title: "Idempotency capacity exceeded",
                detail: "This tenant cannot accept another distinct idempotent mutation until capacity is released.",
                extensions: new Dictionary<string, object?>
                {
                    ["code"] = "idempotency_capacity_exceeded",
                    ["correlationId"] = httpRequest.HttpContext.TraceIdentifier
                });
        }

        return Results.NoContent();
    }

    private static async Task<IResult> ListAuditEventsAsync(
        Guid customerId,
        HttpRequest httpRequest,
        ClaimsPrincipal principal,
        AccessService access,
        ControlPlaneRepository repository,
        CancellationToken cancellationToken)
    {
        var subject = GetSubject(principal);
        var accessScope = await GetCustomerReadScopeAsync(access, subject, customerId, cancellationToken);
        if (accessScope == CustomerReadScope.None)
        {
            return Results.NotFound();
        }

        EstablishCustomerReadAuditScope(httpRequest.HttpContext, customerId, accessScope);
        return Results.Ok(await repository.ListAuditEventsAsync(subject, customerId, cancellationToken));
    }

    private static async Task<CustomerReadScope> GetCustomerReadScopeAsync(
        AccessService access,
        string subject,
        Guid customerId,
        CancellationToken cancellationToken)
    {
        if (await access.IsPlatformAdministratorAsync(subject, cancellationToken))
        {
            return CustomerReadScope.Platform;
        }

        var roles = await access.GetCustomerRolesAsync(subject, customerId, cancellationToken);
        return roles.Overlaps(RoleKeys.CustomerReaders) ? CustomerReadScope.Tenant : CustomerReadScope.None;
    }

    private static void EstablishCustomerReadAuditScope(
        HttpContext context,
        Guid customerId,
        CustomerReadScope accessScope)
    {
        if (accessScope == CustomerReadScope.Platform)
        {
            SecurityAuditScope.EstablishPlatform(context);
            return;
        }

        SecurityAuditScope.EstablishTenant(context, customerId);
    }

    private enum CustomerReadScope
    {
        None,
        Tenant,
        Platform
    }

    private static string GetSubject(ClaimsPrincipal principal) =>
        principal.FindFirstValue("sub")
        ?? principal.FindFirstValue(ClaimTypes.NameIdentifier)
        ?? throw new UnauthorizedAccessException("Authenticated identity has no subject claim.");
}
