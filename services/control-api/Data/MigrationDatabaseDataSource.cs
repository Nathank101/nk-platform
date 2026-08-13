using Npgsql;

namespace NkPlatform.ControlApi.Data;

public sealed class MigrationDatabaseDataSource(string connectionString) : IAsyncDisposable
{
    public NpgsqlDataSource DataSource { get; } = Build(connectionString);

    public ValueTask DisposeAsync() => DataSource.DisposeAsync();

    private static NpgsqlDataSource Build(string connectionString)
    {
        var builder = new NpgsqlDataSourceBuilder(connectionString);
        builder.EnableParameterLogging(false);
        return builder.Build();
    }
}
