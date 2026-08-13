using System.Reflection;
using Npgsql;

namespace NkPlatform.ControlApi.Data;

public sealed class DevelopmentSeedService(MigrationDatabaseDataSource migrationDatabase, ILogger<DevelopmentSeedService> logger)
{
    private const string SeedResource = "NkPlatform.ControlApi.Database.Seed.development.sql";

    public async Task ApplyAsync(IHostEnvironment environment, CancellationToken cancellationToken)
    {
        if (!environment.IsDevelopment())
        {
            throw new InvalidOperationException("Development seed data is forbidden outside the Development environment.");
        }

        var assembly = typeof(DevelopmentSeedService).Assembly;
        await using var stream = assembly.GetManifestResourceStream(SeedResource)
            ?? throw new InvalidOperationException("Development seed resource is missing.");
        using var reader = new StreamReader(stream);
        var sql = await reader.ReadToEndAsync(cancellationToken);

        await using var connection = await migrationDatabase.DataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection, transaction) { CommandTimeout = 60 };
        await command.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        logger.LogInformation("Applied safe development seed data");
    }
}
