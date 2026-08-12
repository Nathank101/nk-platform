using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace NkPlatform.ControlApi.Authentication;

public sealed partial class DevelopmentAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> schemeOptions,
    IOptions<NkAuthenticationOptions> authenticationOptions,
    ILoggerFactory logger,
    UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(schemeOptions, logger, encoder)
{
    public const string SchemeName = "NK-Development";

    [GeneratedRegex("^[a-zA-Z0-9][a-zA-Z0-9._@-]{0,127}$", RegexOptions.CultureInvariant)]
    private static partial Regex SubjectPattern();

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var headerName = authenticationOptions.Value.DevelopmentHeaderName;
        if (!Request.Headers.TryGetValue(headerName, out var values))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        if (values.Count != 1 || string.IsNullOrWhiteSpace(values[0]) || !SubjectPattern().IsMatch(values[0]!))
        {
            return Task.FromResult(AuthenticateResult.Fail("Invalid development subject."));
        }

        var subject = values[0]!.Trim();
        var identity = new ClaimsIdentity(
            [
                new Claim("sub", subject),
                new Claim(ClaimTypes.NameIdentifier, subject),
                new Claim(ClaimTypes.Name, subject),
                new Claim("nk_authentication_mode", "development")
            ],
            SchemeName);

        return Task.FromResult(AuthenticateResult.Success(
            new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }
}
