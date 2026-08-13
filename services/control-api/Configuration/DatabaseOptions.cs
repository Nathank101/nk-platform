namespace NkPlatform.ControlApi.Configuration;

public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    public string MigrationConnectionString { get; init; } = string.Empty;
    public string ApplicationConnectionString { get; init; } = string.Empty;
    public string PlatformConnectionString { get; init; } = string.Empty;
    public string AuditConnectionString { get; init; } = string.Empty;
    public string ContextCapability { get; init; } = string.Empty;
}
