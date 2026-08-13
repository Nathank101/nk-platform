using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace NkPlatform.ControlApi.IntegrationTests;

public sealed class AuthenticationConfigurationTests
{
    [Fact]
    public void Development_authentication_cannot_start_in_production()
    {
        using var factory = new ProductionDevelopmentAuthFactory();
        Assert.ThrowsAny<Exception>(() => factory.CreateClient());
    }

    [Fact]
    public void Production_invalid_database_secret_configuration_cannot_start()
    {
        using var factory = new ProductionInvalidDatabaseFactory();
        Assert.ThrowsAny<Exception>(() => factory.CreateClient());
    }

    private sealed class ProductionDevelopmentAuthFactory : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(Environments.Production);
            builder.ConfigureAppConfiguration((_, configuration) =>
            {
                var applicationCredentialMaterial = "authentication-config-a-" + new string('a', 32);
                var platformCredentialMaterial = "authentication-config-b-" + new string('b', 32);
                var auditCredentialMaterial = "authentication-config-c-" + new string('c', 32);
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Authentication:Mode"] = "Development",
                    ["Database:MigrationConnectionString"] = string.Empty,
                    ["Database:ApplicationConnectionString"] = $"Host=127.0.0.1;Database=auth_config;Username=auth_app;Password={applicationCredentialMaterial}",
                    ["Database:PlatformConnectionString"] = $"Host=127.0.0.1;Database=auth_config;Username=auth_platform;Password={platformCredentialMaterial}",
                    ["Database:AuditConnectionString"] = $"Host=127.0.0.1;Database=auth_config;Username=auth_audit;Password={auditCredentialMaterial}",
                    ["Database:ContextCapability"] = "authentication-config-context-" + new string('d', 32)
                });
            });
        }
    }

    private sealed class ProductionInvalidDatabaseFactory : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(Environments.Production);
            builder.ConfigureAppConfiguration((_, configuration) =>
            {
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Authentication:Mode"] = "Oidc",
                    ["Authentication:Authority"] = "https://identity.example.invalid",
                    ["Authentication:Audience"] = "nk-control-api",
                    ["Database:MigrationConnectionString"] = string.Empty,
                    ["Database:ApplicationConnectionString"] = "Host=127.0.0.1;Database=nk;Username=app;Password=REPLACE_WITH_INVALID_APPLICATION_PLACEHOLDER",
                    ["Database:PlatformConnectionString"] = "Host=127.0.0.1;Database=nk;Username=platform;Password=REPLACE_WITH_INVALID_PLATFORM_PLACEHOLDER",
                    ["Database:AuditConnectionString"] = "Host=127.0.0.1;Database=nk;Username=audit;Password=REPLACE_WITH_INVALID_AUDIT_PLACEHOLDER",
                    ["Database:ContextCapability"] = "REPLACE_WITH_INVALID_CONTEXT_PLACEHOLDER"
                });
            });
        }
    }
}
