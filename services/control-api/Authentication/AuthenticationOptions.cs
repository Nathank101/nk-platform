namespace NkPlatform.ControlApi.Authentication;

public sealed class NkAuthenticationOptions
{
    public const string SectionName = "Authentication";
    public const string DevelopmentMode = "Development";
    public const string OidcMode = "Oidc";

    public string Mode { get; init; } = OidcMode;
    public string? Authority { get; init; }
    public string? Audience { get; init; }
    public bool RequireHttpsMetadata { get; init; } = true;
    public string DevelopmentHeaderName { get; init; } = "X-NK-Dev-Subject";
}
