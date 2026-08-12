using Npgsql;

namespace NkPlatform.ControlApi.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class DatabaseSecurityTests(PostgresFixture database)
{
    [Fact]
    public async Task Missing_tenant_context_denies_rows()
    {
        await using var connection = await OpenApplicationConnectionAsync("northstar-admin", tenantId: null);
        await using var command = new NpgsqlCommand("SELECT count(*) FROM nk.sites", connection.Connection, connection.Transaction);
        Assert.Equal(0L, await command.ExecuteScalarAsync());
    }

    [Fact]
    public async Task Rls_prevents_direct_cross_tenant_query()
    {
        var brightwell = await database.CustomerIdAsync("brightwell");
        await using var connection = await OpenApplicationConnectionAsync("northstar-admin", brightwell);
        await using var command = new NpgsqlCommand("SELECT count(*) FROM nk.sites WHERE tenant_id = @tenant_id", connection.Connection, connection.Transaction);
        command.Parameters.AddWithValue("tenant_id", brightwell);
        Assert.Equal(0L, await command.ExecuteScalarAsync());

        await using var substitutedSubject = new NpgsqlCommand(
            "SELECT count(*) FROM nk.accessible_customers('harbour-admin')",
            connection.Connection,
            connection.Transaction);
        Assert.Equal(0L, await substitutedSubject.ExecuteScalarAsync());

        await using var substitutedPlatformAdministrator = new NpgsqlCommand(
            "SELECT nk.is_platform_administrator('platform-admin')",
            connection.Connection,
            connection.Transaction);
        Assert.False((bool)(await substitutedPlatformAdministrator.ExecuteScalarAsync() ?? true));
    }

    [Fact]
    public async Task Ordinary_application_role_cannot_update_or_delete_audit_events()
    {
        var alder = await database.CustomerIdAsync("alder-finch");
        await using var connection = await OpenApplicationConnectionAsync("alder-admin", alder);

        await using var update = new NpgsqlCommand("UPDATE nk.audit_events SET action = 'tampered' WHERE tenant_id = @tenant_id", connection.Connection, connection.Transaction);
        update.Parameters.AddWithValue("tenant_id", alder);
        var updateError = await Assert.ThrowsAsync<PostgresException>(() => update.ExecuteNonQueryAsync());
        Assert.Equal("42501", updateError.SqlState);

        await connection.Transaction.RollbackAsync();
        await using var second = await OpenApplicationConnectionAsync("alder-admin", alder);
        await using var delete = new NpgsqlCommand("DELETE FROM nk.audit_events WHERE tenant_id = @tenant_id", second.Connection, second.Transaction);
        delete.Parameters.AddWithValue("tenant_id", alder);
        var deleteError = await Assert.ThrowsAsync<PostgresException>(() => delete.ExecuteNonQueryAsync());
        Assert.Equal("42501", deleteError.SqlState);
    }

    private async Task<TestDatabaseSession> OpenApplicationConnectionAsync(string subject, Guid? tenantId)
    {
        var connection = new NpgsqlConnection(database.DatabaseConnectionString);
        await connection.OpenAsync();
        var transaction = await connection.BeginTransactionAsync();
        await using (var role = new NpgsqlCommand("SET LOCAL ROLE nk_app", connection, transaction))
        {
            await role.ExecuteNonQueryAsync();
        }

        await using (var context = new NpgsqlCommand("SELECT set_config('nk.subject', @subject, true), set_config('nk.tenant_id', @tenant_id, true)", connection, transaction))
        {
            context.Parameters.AddWithValue("subject", subject);
            context.Parameters.AddWithValue("tenant_id", tenantId?.ToString() ?? string.Empty);
            await context.ExecuteNonQueryAsync();
        }

        return new TestDatabaseSession(connection, transaction);
    }

    private sealed class TestDatabaseSession(NpgsqlConnection connection, NpgsqlTransaction transaction) : IAsyncDisposable
    {
        public NpgsqlConnection Connection { get; } = connection;
        public NpgsqlTransaction Transaction { get; } = transaction;

        public async ValueTask DisposeAsync()
        {
            await Transaction.DisposeAsync();
            await Connection.DisposeAsync();
        }
    }
}
