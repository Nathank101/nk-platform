namespace NkPlatform.ControlApi.Middleware;

internal sealed record EstablishedSecurityAuditScope(
    string Kind,
    Guid? TenantId = null,
    Guid? ProviderId = null);

public static class SecurityAuditScope
{
    private static readonly object ScopeKey = new();

    public static void EstablishTenant(HttpContext context, Guid tenantId) =>
        context.Items[ScopeKey] = new EstablishedSecurityAuditScope("tenant", TenantId: tenantId);

    public static void EstablishProvider(HttpContext context, Guid providerId) =>
        context.Items[ScopeKey] = new EstablishedSecurityAuditScope("provider", ProviderId: providerId);

    public static void EstablishPlatform(HttpContext context) =>
        context.Items[ScopeKey] = new EstablishedSecurityAuditScope("platform");

    internal static EstablishedSecurityAuditScope? GetEstablished(HttpContext context) =>
        context.Items.TryGetValue(ScopeKey, out var value)
            ? value as EstablishedSecurityAuditScope
            : null;
}
