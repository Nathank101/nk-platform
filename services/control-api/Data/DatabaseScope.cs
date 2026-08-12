namespace NkPlatform.ControlApi.Data;

public enum DatabaseRole
{
    Application,
    Platform,
    AuditWriter
}

public sealed record DatabaseScope(
    DatabaseRole Role,
    string Subject,
    Guid? TenantId = null,
    Guid? ProviderId = null,
    string? CorrelationId = null);
