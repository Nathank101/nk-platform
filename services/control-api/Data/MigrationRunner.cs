using System.Reflection;
using Npgsql;

namespace NkPlatform.ControlApi.Data;

public sealed class MigrationRunner(
    MigrationDatabaseDataSource migrationDatabase,
    RuntimeDatabaseLoginProvisioner loginProvisioner,
    ILogger<MigrationRunner> logger)
{
    private const string ResourceMarker = ".Database.Migrations.";

    public async Task ApplyAsync(CancellationToken cancellationToken)
    {
        await using var connection = await migrationDatabase.DataSource.OpenConnectionAsync(cancellationToken);
        await using (var bootstrap = new NpgsqlCommand("""
            CREATE SCHEMA IF NOT EXISTS nk;
            CREATE TABLE IF NOT EXISTS nk.schema_migrations (
                version text PRIMARY KEY,
                applied_at timestamptz NOT NULL DEFAULT clock_timestamp()
            );
            """, connection))
        {
            await bootstrap.ExecuteNonQueryAsync(cancellationToken);
        }

        var assembly = typeof(MigrationRunner).Assembly;
        var migrations = assembly.GetManifestResourceNames()
            .Where(name => name.Contains(ResourceMarker, StringComparison.Ordinal) && name.EndsWith(".sql", StringComparison.Ordinal))
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        foreach (var resourceName in migrations)
        {
            var version = resourceName[(resourceName.IndexOf(ResourceMarker, StringComparison.Ordinal) + ResourceMarker.Length)..^4];
            await using var exists = new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM nk.schema_migrations WHERE version = @version)", connection);
            exists.Parameters.AddWithValue("version", version);
            if ((bool)(await exists.ExecuteScalarAsync(cancellationToken) ?? false))
            {
                continue;
            }

            await using var stream = assembly.GetManifestResourceStream(resourceName)
                ?? throw new InvalidOperationException($"Migration resource {resourceName} was not found.");
            using var reader = new StreamReader(stream);
            var sql = await reader.ReadToEndAsync(cancellationToken);

            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            await using (var command = new NpgsqlCommand(sql, connection, transaction))
            {
                command.CommandTimeout = 60;
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            await using (var record = new NpgsqlCommand("INSERT INTO nk.schema_migrations (version) VALUES (@version)", connection, transaction))
            {
                record.Parameters.AddWithValue("version", version);
                await record.ExecuteNonQueryAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
            logger.LogInformation("Applied database migration {MigrationVersion}", version);
        }

        await loginProvisioner.ApplyAsync(cancellationToken);
    }
}
