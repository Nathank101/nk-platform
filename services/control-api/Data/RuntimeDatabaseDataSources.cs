using NkPlatform.ControlApi.Configuration;
using Npgsql;

namespace NkPlatform.ControlApi.Data;

public sealed class RuntimeDatabaseDataSources : IAsyncDisposable
{
    public RuntimeDatabaseDataSources(DatabaseOptions options)
    {
        Application = Build(options.ApplicationConnectionString);
        Platform = Build(options.PlatformConnectionString);
        Audit = Build(options.AuditConnectionString);
    }

    public NpgsqlDataSource Application { get; }
    public NpgsqlDataSource Platform { get; }
    public NpgsqlDataSource Audit { get; }

    public NpgsqlDataSource ForRole(DatabaseRole role) => role switch
    {
        DatabaseRole.Application => Application,
        DatabaseRole.Platform => Platform,
        DatabaseRole.AuditWriter => Audit,
        _ => throw new ArgumentOutOfRangeException(nameof(role))
    };

    public async ValueTask DisposeAsync()
    {
        await Application.DisposeAsync();
        await Platform.DisposeAsync();
        await Audit.DisposeAsync();
    }

    private static NpgsqlDataSource Build(string connectionString)
    {
        var builder = new NpgsqlDataSourceBuilder(connectionString);
        builder.EnableParameterLogging(false);
        return builder.Build();
    }
}
