using NkPlatform.ControlApi.Data;
using Npgsql;

namespace NkPlatform.ControlApi.Api;

public static class HealthEndpoints
{
    public static IEndpointRouteBuilder MapHealthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/health/live", () => Results.Ok(new
        {
            status = "healthy",
            service = "nk-control-api",
            timestamp = DateTimeOffset.UtcNow
        }))
            .AllowAnonymous()
            .WithName("Liveness")
            .WithTags("Health");

        endpoints.MapGet("/health/ready", async (RuntimeDatabaseDataSources dataSources, CancellationToken cancellationToken) =>
            {
                try
                {
                    await using var connection = await dataSources.Application.OpenConnectionAsync(cancellationToken);
                    await using var command = new NpgsqlCommand("SELECT 1", connection);
                    await command.ExecuteScalarAsync(cancellationToken);
                    return Results.Ok(new { status = "ready", database = "available" });
                }
                catch
                {
                    return Results.Json(new { status = "not_ready", database = "unavailable" }, statusCode: StatusCodes.Status503ServiceUnavailable);
                }
            })
            .AllowAnonymous()
            .WithName("Readiness")
            .WithTags("Health");

        return endpoints;
    }
}
