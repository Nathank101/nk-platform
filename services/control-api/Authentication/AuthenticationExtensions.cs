using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

namespace NkPlatform.ControlApi.Authentication;

public static class AuthenticationExtensions
{
    public static IServiceCollection AddNkAuthentication(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        var options = configuration.GetSection(NkAuthenticationOptions.SectionName).Get<NkAuthenticationOptions>()
            ?? new NkAuthenticationOptions();

        if (options.Mode.Equals(NkAuthenticationOptions.DevelopmentMode, StringComparison.OrdinalIgnoreCase))
        {
            if (!environment.IsDevelopment())
            {
                throw new InvalidOperationException("Development authentication is forbidden outside the Development environment.");
            }

            services.Configure<NkAuthenticationOptions>(configuration.GetSection(NkAuthenticationOptions.SectionName));
            services.AddAuthentication(DevelopmentAuthenticationHandler.SchemeName)
                .AddScheme<AuthenticationSchemeOptions, DevelopmentAuthenticationHandler>(
                    DevelopmentAuthenticationHandler.SchemeName,
                    _ => { });
            return services;
        }

        if (!options.Mode.Equals(NkAuthenticationOptions.OidcMode, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Authentication mode must be either Oidc or Development.");
        }

        if (string.IsNullOrWhiteSpace(options.Authority) || string.IsNullOrWhiteSpace(options.Audience))
        {
            throw new InvalidOperationException("OIDC Authority and Audience are required outside development authentication mode.");
        }

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(jwt =>
            {
                jwt.Authority = options.Authority;
                jwt.Audience = options.Audience;
                jwt.RequireHttpsMetadata = options.RequireHttpsMetadata;
                jwt.MapInboundClaims = false;
                jwt.TokenValidationParameters = new TokenValidationParameters
                {
                    NameClaimType = "name",
                    RoleClaimType = "role",
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromMinutes(1)
                };
                jwt.Events = new JwtBearerEvents
                {
                    OnTokenValidated = context =>
                    {
                        var subject = context.Principal?.FindFirstValue("sub");
                        if (string.IsNullOrWhiteSpace(subject))
                        {
                            context.Fail("A subject claim is required.");
                        }

                        return Task.CompletedTask;
                    }
                };
            });

        return services;
    }
}
