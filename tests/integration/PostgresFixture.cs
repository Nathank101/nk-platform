using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using NkPlatform.ControlApi.Data;
using Npgsql;

namespace NkPlatform.ControlApi.IntegrationTests;

public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly string databaseName = $"nk_stage1_test_{Guid.NewGuid():N}";
    private readonly string adminConnectionString;

    public PostgresFixture()
    {
        adminConnectionString = Environment.GetEnvironmentVariable("NK_TEST_DATABASE_ADMIN")
            ?? "Host=127.0.0.1;Port=54320;Database=postgres;Username=nk_dev;Password=REPLACE_WITH_A_LONG_RANDOM_LOCAL_ONLY_VALUE;Include Error Detail=false";
    }

    public string DatabaseConnectionString { get; private set; } = string.Empty;
    public NkApiFactory Factory { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await using (var admin = new NpgsqlConnection(adminConnectionString))
        {
            await admin.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{databaseName}\"", admin);
            await create.ExecuteNonQueryAsync();
        }

        var builder = new NpgsqlConnectionStringBuilder(adminConnectionString) { Database = databaseName };
        DatabaseConnectionString = builder.ConnectionString;

        await using var dataSource = NpgsqlDataSource.Create(DatabaseConnectionString);
        var migrations = new MigrationRunner(dataSource, NullLogger<MigrationRunner>.Instance);
        await migrations.ApplyAsync(CancellationToken.None);
        var seed = new DevelopmentSeedService(dataSource, NullLogger<DevelopmentSeedService>.Instance);
        await seed.ApplyAsync(new TestHostEnvironment(), CancellationToken.None);

        Factory = new NkApiFactory(DatabaseConnectionString);
    }

    public async Task DisposeAsync()
    {
        if (Factory is not null)
        {
            await Factory.DisposeAsync();
        }

        await using var admin = new NpgsqlConnection(adminConnectionString);
        await admin.OpenAsync();
        await using (var terminate = new NpgsqlCommand("""
            SELECT pg_terminate_backend(pid)
            FROM pg_stat_activity
            WHERE datname = @database_name AND pid <> pg_backend_pid()
            """, admin))
        {
            terminate.Parameters.AddWithValue("database_name", databaseName);
            await terminate.ExecuteNonQueryAsync();
        }

        await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{databaseName}\"", admin);
        await drop.ExecuteNonQueryAsync();
    }

    public async Task<Guid> CustomerIdAsync(string slug)
    {
        await using var connection = new NpgsqlConnection(DatabaseConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT id FROM nk.customers WHERE slug = @slug", connection);
        command.Parameters.AddWithValue("slug", slug);
        return (Guid)(await command.ExecuteScalarAsync() ?? throw new InvalidOperationException($"Customer {slug} is missing."));
    }

    public async Task<Guid> MembershipIdAsync(string subject)
    {
        await using var connection = new NpgsqlConnection(DatabaseConnectionString);
        await connection.OpenAsync();
        const string sql = """
            SELECT m.id FROM nk.memberships m
            JOIN nk.user_identities u ON u.id = m.user_identity_id
            WHERE u.external_subject = @subject AND m.is_active
            """;
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("subject", subject);
        return (Guid)(await command.ExecuteScalarAsync() ?? throw new InvalidOperationException($"Membership {subject} is missing."));
    }

    public async Task<SeededMembership> CreateDedicatedCustomerMembershipAsync(
        string customerSlug,
        string roleKey = "customer_viewer")
    {
        var suffix = Guid.NewGuid().ToString("N");
        var subject = $"integration-member-{suffix}";
        await using var connection = new NpgsqlConnection(DatabaseConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        Guid identityId;
        await using (var identity = new NpgsqlCommand("""
            INSERT INTO nk.user_identities (external_subject, display_name, email)
            VALUES (@subject, 'Dedicated integration member', @email)
            RETURNING id
            """, connection, transaction))
        {
            identity.Parameters.AddWithValue("subject", subject);
            identity.Parameters.AddWithValue("email", $"{suffix}@example.invalid");
            identityId = (Guid)(await identity.ExecuteScalarAsync()
                ?? throw new InvalidOperationException("Failed to create the dedicated test identity."));
        }

        Guid membershipId;
        Guid customerId;
        await using (var membership = new NpgsqlCommand("""
            INSERT INTO nk.memberships (user_identity_id, scope_type, tenant_id)
            SELECT @identity_id, 'customer', c.id
            FROM nk.customers c
            WHERE c.slug = @customer_slug
            RETURNING id, tenant_id
            """, connection, transaction))
        {
            membership.Parameters.AddWithValue("identity_id", identityId);
            membership.Parameters.AddWithValue("customer_slug", customerSlug);
            await using var reader = await membership.ExecuteReaderAsync();
            if (!await reader.ReadAsync())
            {
                throw new InvalidOperationException($"Customer {customerSlug} is missing.");
            }

            membershipId = reader.GetGuid(0);
            customerId = reader.GetGuid(1);
        }

        await using (var role = new NpgsqlCommand("""
            INSERT INTO nk.role_assignments (membership_id, role_key)
            VALUES (@membership_id, @role_key)
            """, connection, transaction))
        {
            role.Parameters.AddWithValue("membership_id", membershipId);
            role.Parameters.AddWithValue("role_key", roleKey);
            await role.ExecuteNonQueryAsync();
        }

        await transaction.CommitAsync();
        return new SeededMembership(membershipId, identityId, customerId, subject);
    }

    public async Task<long> AuditEventCountAsync(string subject, string outcome)
    {
        await using var connection = new NpgsqlConnection(DatabaseConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM nk.audit_events WHERE actor_subject = @subject AND outcome = @outcome",
            connection);
        command.Parameters.AddWithValue("subject", subject);
        command.Parameters.AddWithValue("outcome", outcome);
        return (long)(await command.ExecuteScalarAsync() ?? 0L);
    }

    public async Task<long> DomainAuditEventCountAsync(string action, Guid resourceId)
    {
        await using var connection = new NpgsqlConnection(DatabaseConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM nk.audit_events WHERE action = @action AND resource_id = @resource_id",
            connection);
        command.Parameters.AddWithValue("action", action);
        command.Parameters.AddWithValue("resource_id", resourceId);
        return (long)(await command.ExecuteScalarAsync() ?? 0L);
    }

    public async Task<IReadOnlyList<AuditEventDetails>> AuditEventsByCorrelationAsync(string correlationId)
    {
        await using var connection = new NpgsqlConnection(DatabaseConnectionString);
        await connection.OpenAsync();
        const string sql = """
            SELECT actor_subject, provider_id, tenant_id, action, resource_type,
                   resource_id, outcome, correlation_id, metadata::text
            FROM nk.audit_events
            WHERE correlation_id = @correlation_id
            ORDER BY occurred_at, id
            """;
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("correlation_id", correlationId);
        await using var reader = await command.ExecuteReaderAsync();
        var events = new List<AuditEventDetails>();
        while (await reader.ReadAsync())
        {
            events.Add(new AuditEventDetails(
                reader.GetString(0),
                reader.IsDBNull(1) ? null : reader.GetGuid(1),
                reader.IsDBNull(2) ? null : reader.GetGuid(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetGuid(5),
                reader.GetString(6),
                reader.GetString(7),
                reader.GetString(8)));
        }

        return events;
    }

    private sealed class TestHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "NkPlatform.ControlApi.IntegrationTests";
        public string ContentRootPath { get; set; } = Directory.GetCurrentDirectory();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}

public sealed record AuditEventDetails(
    string ActorSubject,
    Guid? ProviderId,
    Guid? TenantId,
    string Action,
    string ResourceType,
    Guid? ResourceId,
    string Outcome,
    string CorrelationId,
    string Metadata);

public sealed record SeededMembership(
    Guid MembershipId,
    Guid UserIdentityId,
    Guid CustomerId,
    string Subject);

public sealed class NkApiFactory(string databaseConnectionString) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(Environments.Development);
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Authentication:Mode"] = "Development",
                ["Authentication:DevelopmentHeaderName"] = "X-NK-Dev-Subject",
                ["Database:ConnectionString"] = databaseConnectionString
            });
        });
    }
}

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class PostgresCollection : ICollectionFixture<PostgresFixture>
{
    public const string Name = "postgres-security";
}
