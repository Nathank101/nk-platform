using NkPlatform.ControlApi.Api;
using Npgsql;

namespace NkPlatform.ControlApi.Data;

public sealed class AccessService(DatabaseSessionFactory sessions)
{
    public async Task<bool> IsPlatformAdministratorAsync(string subject, CancellationToken cancellationToken)
    {
        await using var session = await sessions.OpenAsync(new DatabaseScope(DatabaseRole.Application, subject), cancellationToken);
        await using var command = new NpgsqlCommand("SELECT nk.is_platform_administrator(@subject)", session.Connection, session.Transaction);
        command.Parameters.AddWithValue("subject", subject);
        return (bool)(await command.ExecuteScalarAsync(cancellationToken) ?? false);
    }

    public Task<IReadOnlySet<string>> GetCustomerRolesAsync(string subject, Guid customerId, CancellationToken cancellationToken) =>
        GetRolesAsync(subject, customerId, "SELECT role_key FROM nk.roles_for_customer(@subject, @scope_id) AS role_key", cancellationToken);

    public Task<IReadOnlySet<string>> GetProviderRolesAsync(string subject, Guid providerId, CancellationToken cancellationToken) =>
        GetRolesAsync(subject, providerId, "SELECT role_key FROM nk.roles_for_provider(@subject, @scope_id) AS role_key", cancellationToken);

    public async Task<ActorContextResponse?> GetActorContextAsync(string subject, CancellationToken cancellationToken)
    {
        var platformAdministrator = await IsPlatformAdministratorAsync(subject, cancellationToken);
        var role = platformAdministrator ? DatabaseRole.Platform : DatabaseRole.Application;
        await using var session = await sessions.OpenAsync(new DatabaseScope(role, subject), cancellationToken);

        const string identitySql = """
            SELECT id, display_name, email
            FROM nk.user_identities
            WHERE external_subject = @subject AND is_active
            """;
        await using var identityCommand = new NpgsqlCommand(identitySql, session.Connection, session.Transaction);
        identityCommand.Parameters.AddWithValue("subject", subject);
        await using var identityReader = await identityCommand.ExecuteReaderAsync(cancellationToken);
        if (!await identityReader.ReadAsync(cancellationToken))
        {
            return null;
        }

        var identityId = identityReader.GetGuid(0);
        var displayName = identityReader.GetString(1);
        var email = identityReader.IsDBNull(2) ? null : identityReader.GetString(2);
        await identityReader.DisposeAsync();

        var providers = new List<ServiceProviderSummary>();
        var providerSql = platformAdministrator
            ? "SELECT id, name, slug FROM nk.service_providers ORDER BY name"
            : "SELECT id, name, slug FROM nk.accessible_service_providers(@subject)";
        await using (var providerCommand = new NpgsqlCommand(providerSql, session.Connection, session.Transaction))
        {
            providerCommand.Parameters.AddWithValue("subject", subject);
            await using var reader = await providerCommand.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                providers.Add(new ServiceProviderSummary(reader.GetGuid(0), reader.GetString(1), reader.GetString(2)));
            }
        }

        var customers = new List<CustomerSummary>();
        var customerSql = platformAdministrator
            ? "SELECT id, service_provider_id, name, slug FROM nk.customers ORDER BY name"
            : "SELECT id, service_provider_id, name, slug FROM nk.accessible_customers(@subject)";
        await using (var customerCommand = new NpgsqlCommand(customerSql, session.Connection, session.Transaction))
        {
            customerCommand.Parameters.AddWithValue("subject", subject);
            await using var reader = await customerCommand.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                customers.Add(new CustomerSummary(reader.GetGuid(0), reader.GetGuid(1), reader.GetString(2), reader.GetString(3)));
            }
        }

        await session.CommitAsync(cancellationToken);
        return new ActorContextResponse(identityId, subject, displayName, email, platformAdministrator, providers, customers);
    }

    private async Task<IReadOnlySet<string>> GetRolesAsync(
        string subject,
        Guid scopeId,
        string sql,
        CancellationToken cancellationToken)
    {
        await using var session = await sessions.OpenAsync(new DatabaseScope(DatabaseRole.Application, subject), cancellationToken);
        await using var command = new NpgsqlCommand(sql, session.Connection, session.Transaction);
        command.Parameters.AddWithValue("subject", subject);
        command.Parameters.AddWithValue("scope_id", scopeId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var roles = new HashSet<string>(StringComparer.Ordinal);
        while (await reader.ReadAsync(cancellationToken))
        {
            roles.Add(reader.GetString(0));
        }

        return roles;
    }
}
