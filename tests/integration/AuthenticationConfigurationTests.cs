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

    private sealed class ProductionDevelopmentAuthFactory : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(Environments.Production);
            builder.ConfigureAppConfiguration((_, configuration) =>
            {
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Authentication:Mode"] = "Development",
                    ["Database:ConnectionString"] = "Host=127.0.0.1;Database=not_used;Username=not_used;Password=not_used"
                });
            });
        }
    }
}
