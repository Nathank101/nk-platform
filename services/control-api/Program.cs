using System.Text.Json;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Options;
using NkPlatform.ControlApi.Api;
using NkPlatform.ControlApi.Authentication;
using NkPlatform.ControlApi.Configuration;
using NkPlatform.ControlApi.Data;
using NkPlatform.ControlApi.Middleware;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);
var migrationMode = args.Length > 0 && args[0].Equals("migrate", StringComparison.OrdinalIgnoreCase);

builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole(options => options.JsonWriterOptions = new JsonWriterOptions { Indented = false });

builder.Services.AddProblemDetails(options =>
{
    options.CustomizeProblemDetails = context =>
    {
        context.ProblemDetails.Extensions["correlationId"] = context.HttpContext.TraceIdentifier;
        context.ProblemDetails.Extensions.Remove("exception");
    };
});
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddHttpContextAccessor();

builder.Services.AddSingleton<IValidateOptions<DatabaseOptions>>(new DatabaseOptionsValidator(migrationMode));
builder.Services.AddOptions<DatabaseOptions>()
    .Bind(builder.Configuration.GetSection(DatabaseOptions.SectionName))
    .ValidateOnStart();
builder.Services.AddOptions<IdempotencyOptions>()
    .Bind(builder.Configuration.GetSection(IdempotencyOptions.SectionName))
    .Validate(options => options.MaxRecordsPerTenant is >= 1 and <= 1_000_000,
        "Idempotency MaxRecordsPerTenant must be explicitly bounded between 1 and 1,000,000.")
    .ValidateOnStart();

builder.Services.AddSingleton(serviceProvider =>
{
    var options = serviceProvider.GetRequiredService<IOptions<DatabaseOptions>>().Value;
    return new RuntimeDatabaseDataSources(options);
});
builder.Services.AddSingleton(serviceProvider =>
{
    var options = serviceProvider.GetRequiredService<IOptions<DatabaseOptions>>().Value;
    return new MigrationDatabaseDataSource(options.MigrationConnectionString);
});
builder.Services.AddSingleton(serviceProvider => serviceProvider.GetRequiredService<IOptions<DatabaseOptions>>().Value);
builder.Services.AddSingleton(serviceProvider => serviceProvider.GetRequiredService<IOptions<IdempotencyOptions>>().Value);

builder.Services.AddNkAuthentication(builder.Configuration, builder.Environment);
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build())
    .AddPolicy(Policies.PlatformAdministrator, policy =>
        policy.AddRequirements(new PlatformAdministratorRequirement()));

builder.Services.AddScoped<DatabaseSessionFactory>();
builder.Services.AddScoped<MigrationRunner>();
builder.Services.AddScoped<DevelopmentSeedService>();
builder.Services.AddScoped<RuntimeDatabaseLoginProvisioner>();
builder.Services.AddScoped<AccessService>();
builder.Services.AddScoped<ControlPlaneRepository>();
builder.Services.AddScoped<IAuditWriter, AuditWriter>();
builder.Services.AddScoped<Microsoft.AspNetCore.Authorization.IAuthorizationHandler, PlatformAdministratorHandler>();
if (!migrationMode)
{
    builder.Services.AddHostedService<RuntimeDatabasePrivilegeValidator>();
}

var app = builder.Build();

if (migrationMode)
{
    await using var scope = app.Services.CreateAsyncScope();
    var migrations = scope.ServiceProvider.GetRequiredService<MigrationRunner>();
    await migrations.ApplyAsync(CancellationToken.None);

    if (args.Skip(1).Any(value => value.Equals("--seed", StringComparison.OrdinalIgnoreCase)))
    {
        var seed = scope.ServiceProvider.GetRequiredService<DevelopmentSeedService>();
        await seed.ApplyAsync(app.Environment, CancellationToken.None);
    }

    return;
}

app.UseForwardedHeaders(new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
    ForwardLimit = 1
});
app.UseMiddleware<CorrelationMiddleware>();
app.UseMiddleware<SecurityAuditMiddleware>();
app.UseExceptionHandler();
app.UseAuthentication();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.MapHealthEndpoints();
app.MapControlPlaneEndpoints();

app.Run();

public partial class Program;
