using System.Security.Claims;
using NkPlatform.ControlApi.Data;

namespace NkPlatform.ControlApi.Middleware;

public sealed record SecurityAuditMetadata(
    string Action,
    string ResourceType,
    string? ResourceRouteValue = null,
    bool TransactionalSuccess = false);

public sealed class SecurityAuditEndpointFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next)
    {
        var result = await next(context);
        var metadata = context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<SecurityAuditMetadata>();
        if (metadata is null)
        {
            return result;
        }

        if (result is not IResult httpResult)
        {
            throw new InvalidOperationException(
                $"Security-audited endpoint {context.HttpContext.GetEndpoint()?.DisplayName} must return IResult.");
        }

        var statusCode = GetStatusCode(httpResult);
        if (SecurityAuditMiddleware.IsHandled(context.HttpContext))
        {
            return httpResult;
        }

        if (metadata.TransactionalSuccess && statusCode < StatusCodes.Status400BadRequest)
        {
            SecurityAuditMiddleware.MarkHandled(context.HttpContext);
            return httpResult;
        }

        return new RequiredSecurityAuditResult(httpResult, metadata, statusCode);
    }

    private static int GetStatusCode(IResult result) =>
        result switch
        {
            IStatusCodeHttpResult { StatusCode: int statusCode } => statusCode,
            Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult => StatusCodes.Status403Forbidden,
            Microsoft.AspNetCore.Http.HttpResults.ChallengeHttpResult => StatusCodes.Status401Unauthorized,
            _ => StatusCodes.Status500InternalServerError
        };
}

internal sealed class RequiredSecurityAuditResult(
    IResult protectedResult,
    SecurityAuditMetadata metadata,
    int statusCode) : IResult
{
    private static readonly TimeSpan PersistenceTimeout = TimeSpan.FromSeconds(5);

    public async Task ExecuteAsync(HttpContext httpContext)
    {
        SecurityAuditMiddleware.MarkHandled(httpContext);
        var auditWriter = httpContext.RequestServices.GetRequiredService<IAuditWriter>();
        var logger = httpContext.RequestServices.GetRequiredService<ILogger<RequiredSecurityAuditResult>>();
        var request = SecurityAuditRequestFactory.Create(httpContext, metadata, statusCode);

        try
        {
            using var timeout = new CancellationTokenSource(PersistenceTimeout);
            await auditWriter.WriteAsync(request, timeout.Token);
        }
        catch (Exception exception)
        {
            logger.LogError(
                exception,
                "Mandatory security audit persistence failed for correlation {CorrelationId}",
                httpContext.TraceIdentifier);
            await WriteServiceUnavailableAsync(httpContext);
            return;
        }

        await protectedResult.ExecuteAsync(httpContext);
    }

    private static Task WriteServiceUnavailableAsync(HttpContext context)
    {
        context.Response.Clear();
        context.Response.Headers[CorrelationMiddleware.HeaderName] = context.TraceIdentifier;
        context.Response.Headers.RetryAfter = "1";
        return Results.Problem(
            statusCode: StatusCodes.Status503ServiceUnavailable,
            title: "Security audit service unavailable",
            detail: "The request could not be completed safely.",
            extensions: new Dictionary<string, object?>
            {
                ["correlationId"] = context.TraceIdentifier
            }).ExecuteAsync(context);
    }
}

internal static class SecurityAuditRequestFactory
{
    public static AuditWriteRequest Create(
        HttpContext context,
        SecurityAuditMetadata metadata,
        int statusCode)
    {
        var succeeded = statusCode < StatusCodes.Status400BadRequest;
        var establishedScope = SecurityAuditScope.GetEstablished(context);
        var resourceId = metadata.ResourceRouteValue is null
            ? null
            : TryRouteGuid(context, metadata.ResourceRouteValue);
        var subject = context.User.FindFirstValue("sub")
            ?? context.User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? "anonymous";

        return new AuditWriteRequest(
            TenantId: establishedScope?.TenantId,
            ProviderId: establishedScope?.ProviderId,
            ActorSubject: subject,
            Action: metadata.Action,
            ResourceType: metadata.ResourceType,
            ResourceId: resourceId,
            Outcome: succeeded ? "success" : statusCode < StatusCodes.Status500InternalServerError ? "denied" : "failure",
            CorrelationId: context.TraceIdentifier,
            Metadata: new Dictionary<string, object?>
            {
                ["statusCode"] = statusCode,
                ["method"] = context.Request.Method,
                ["effectiveScope"] = establishedScope?.Kind ?? "unestablished"
            });
    }

    private static Guid? TryRouteGuid(HttpContext context, string key) =>
        Guid.TryParse(context.Request.RouteValues[key]?.ToString(), out var value) ? value : null;
}
