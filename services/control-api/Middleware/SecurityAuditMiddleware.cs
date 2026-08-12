using NkPlatform.ControlApi.Data;

namespace NkPlatform.ControlApi.Middleware;

public sealed class SecurityAuditMiddleware(RequestDelegate next)
{
    private static readonly object AuditHandledKey = new();
    private static readonly TimeSpan FallbackPersistenceTimeout = TimeSpan.FromSeconds(5);

    public static void MarkHandled(HttpContext context) => context.Items[AuditHandledKey] = true;

    public static bool IsHandled(HttpContext context) => context.Items.ContainsKey(AuditHandledKey);

    public async Task InvokeAsync(HttpContext context, IAuditWriter auditWriter, ILogger<SecurityAuditMiddleware> logger)
    {
        await next(context);

        var metadata = context.GetEndpoint()?.Metadata.GetMetadata<SecurityAuditMetadata>();
        if (metadata is null || context.Items.ContainsKey(AuditHandledKey))
        {
            return;
        }

        try
        {
            using var timeout = new CancellationTokenSource(FallbackPersistenceTimeout);
            await auditWriter.WriteAsync(
                SecurityAuditRequestFactory.Create(context, metadata, context.Response.StatusCode),
                timeout.Token);
        }
        catch (Exception exception)
        {
            logger.LogError(
                exception,
                "Failed to persist fallback security audit event for correlation {CorrelationId}",
                context.TraceIdentifier);
        }
    }
}
