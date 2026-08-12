using System.Net;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace NkPlatform.ControlApi.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class AllowedHostsConfigurationTests(PostgresFixture database)
{
    [Fact]
    public async Task Development_accepts_compose_service_and_localhost_host_headers()
    {
        using var client = database.Factory.CreateClient();

        foreach (var host in new[] { "control-api:8080", "localhost:8080", "127.0.0.1:8080" })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/health/live");
            request.Headers.Host = host;
            using var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
    }

    [Fact]
    public void Shared_default_remains_restrictive_and_excludes_compose_service_name()
    {
        var contentRoot = database.Factory.Services.GetRequiredService<IHostEnvironment>().ContentRootPath;
        var configuration = new ConfigurationBuilder()
            .SetBasePath(contentRoot)
            .AddJsonFile("appsettings.json", optional: false)
            .Build();
        var allowedHosts = configuration["AllowedHosts"]?.Split(';', StringSplitOptions.RemoveEmptyEntries)
            ?? [];

        Assert.Equal(new[] { "localhost", "127.0.0.1" }, allowedHosts);
        Assert.DoesNotContain("*", allowedHosts);
        Assert.DoesNotContain("control-api", allowedHosts);
    }
}
