namespace NkPlatform.ControlApi.Api;

public sealed record ServiceProviderSummary(Guid Id, string Name, string Slug);
public sealed record CustomerSummary(Guid Id, Guid ServiceProviderId, string Name, string Slug);
public sealed record SiteSummary(Guid Id, Guid CustomerId, string Name, string TimeZone, DateTime CreatedAt);
public sealed record MembershipSummary(
    Guid Id,
    Guid UserIdentityId,
    string DisplayName,
    string? Email,
    bool IsActive,
    IReadOnlyList<string> Roles,
    DateTime CreatedAt,
    DateTime? RemovedAt);
public sealed record AuditEventSummary(
    Guid Id,
    DateTime OccurredAt,
    string ActorSubject,
    string Action,
    string ResourceType,
    Guid? ResourceId,
    string Outcome,
    string CorrelationId,
    IReadOnlyDictionary<string, object?> Metadata,
    string IntegrityHash);
public sealed record ActorContextResponse(
    Guid IdentityId,
    string Subject,
    string DisplayName,
    string? Email,
    bool IsPlatformAdministrator,
    IReadOnlyList<ServiceProviderSummary> ServiceProviders,
    IReadOnlyList<CustomerSummary> Customers);
public sealed record CreateSiteRequest(string Name, string? TimeZone);

public static class RoleKeys
{
    public const string PlatformAdministrator = "platform_administrator";
    public const string MspAdministrator = "msp_administrator";
    public const string MspTechnician = "msp_technician";
    public const string CustomerAdministrator = "customer_administrator";
    public const string CustomerViewer = "customer_viewer";

    public static readonly HashSet<string> CustomerReaders =
    [MspAdministrator, MspTechnician, CustomerAdministrator, CustomerViewer];

    public static readonly HashSet<string> CustomerManagers =
    [MspAdministrator, CustomerAdministrator];

    public static readonly HashSet<string> ProviderReaders =
    [MspAdministrator, MspTechnician];
}
