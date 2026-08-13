using Microsoft.Extensions.Logging.Abstractions;
using NkPlatform.ControlApi.Configuration;
using NkPlatform.ControlApi.Data;
using Npgsql;

namespace NkPlatform.ControlApi.IntegrationTests;

[Collection(PostgresCollection.Name)]
public sealed class DatabaseConfigurationSecurityTests(PostgresFixture database)
{
    [Fact]
    public async Task Provisioning_rejects_pairwise_duplicate_runtime_secrets_without_disclosing_them()
    {
        var sharedSecret = $"duplicate-test-{Guid.NewGuid():N}";
        var exception = await AssertProvisioningRejectedAsync(
            sharedSecret,
            sharedSecret,
            $"audit-test-{Guid.NewGuid():N}",
            $"context-test-{Guid.NewGuid():N}");

        Assert.Contains("Database:ApplicationConnectionString", exception.Message, StringComparison.Ordinal);
        Assert.Contains("Database:PlatformConnectionString", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(sharedSecret, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Provisioning_rejects_migration_secret_reuse_without_disclosing_it()
    {
        var migrationPassword = new NpgsqlConnectionStringBuilder(database.DatabaseConnectionString).Password!;
        var exception = await AssertProvisioningRejectedAsync(
            migrationPassword,
            $"platform-test-{Guid.NewGuid():N}",
            $"audit-test-{Guid.NewGuid():N}",
            $"context-test-{Guid.NewGuid():N}");

        Assert.Contains("Database:MigrationConnectionString", exception.Message, StringComparison.Ordinal);
        Assert.Contains("Database:ApplicationConnectionString", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(migrationPassword, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Provisioning_rejects_context_and_migration_secret_reuse()
    {
        var migrationPassword = new NpgsqlConnectionStringBuilder(database.DatabaseConnectionString).Password!;
        var exception = await AssertProvisioningRejectedAsync(
            $"application-test-{Guid.NewGuid():N}",
            $"platform-test-{Guid.NewGuid():N}",
            $"audit-test-{Guid.NewGuid():N}",
            migrationPassword);

        Assert.Contains("Database:MigrationConnectionString", exception.Message, StringComparison.Ordinal);
        Assert.Contains("Database:ContextCapability", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(migrationPassword, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Provisioning_rejects_authentication_equivalent_unicode_secrets()
    {
        var sharedBase = $"unicode-test-{Guid.NewGuid():N}";
        var composed = $"{sharedBase}-\u00e9";
        var decomposed = $"{sharedBase}-e\u0301";
        var exception = await AssertProvisioningRejectedAsync(
            composed,
            decomposed,
            $"audit-test-{Guid.NewGuid():N}",
            $"context-test-{Guid.NewGuid():N}");

        Assert.Contains("Database:ApplicationConnectionString", exception.Message, StringComparison.Ordinal);
        Assert.Contains("Database:PlatformConnectionString", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(composed, exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(decomposed, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Provisioning_rejects_compatibility_normalized_placeholder()
    {
        const string fullWidthPlaceholder = "\uff32\uff25\uff30\uff2c\uff21\uff23\uff25\uff3f\uff37\uff29\uff34\uff28\uff3f\uff21\uff30\uff30\uff2c\uff29\uff23\uff21\uff34\uff29\uff2f\uff2e\uff3f\uff33\uff25\uff23\uff32\uff25\uff34\uff3f\uff13\uff12\uff3f\uff30\uff2c\uff35\uff33\uff3f\uff32\uff21\uff2e\uff24\uff2f\uff2d\uff3f\uff23\uff28\uff21\uff32\uff21\uff23\uff34\uff25\uff32\uff33";
        var exception = await AssertProvisioningRejectedAsync(
            fullWidthPlaceholder,
            $"platform-test-{Guid.NewGuid():N}",
            $"audit-test-{Guid.NewGuid():N}",
            $"context-test-{Guid.NewGuid():N}");

        Assert.Contains("Database:ApplicationConnectionString", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(fullWidthPlaceholder, exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("REPLACE_WITH_APPLICATION_SECRET_32_PLUS_RANDOM_CHARACTERS")]
    [InlineData("this-is-an-example-password-that-must-never-work")]
    [InlineData("CHANGE_ME_DEFAULT_DATABASE_PASSWORD_123456789")]
    public async Task Provisioning_rejects_recognizable_placeholder_values_case_insensitively(string placeholder)
    {
        var exception = await AssertProvisioningRejectedAsync(
            placeholder,
            $"platform-test-{Guid.NewGuid():N}",
            $"audit-test-{Guid.NewGuid():N}",
            $"context-test-{Guid.NewGuid():N}");

        Assert.Contains("Database:ApplicationConnectionString", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(placeholder, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Provisioning_accepts_distinct_non_placeholder_secrets()
    {
        var loginSuffix = Guid.NewGuid().ToString("N")[..12];
        var logins = new[] { $"nk_cfg_app_{loginSuffix}", $"nk_cfg_platform_{loginSuffix}", $"nk_cfg_audit_{loginSuffix}" };
        var options = CreateOptions(
            logins,
            $"application-test-{Guid.NewGuid():N}",
            $"platform-test-{Guid.NewGuid():N}",
            $"audit-test-{Guid.NewGuid():N}",
            $"context-test-{Guid.NewGuid():N}");
        try
        {
            await ApplyProvisionerAsync(options);
        }
        finally
        {
            await RestoreFixtureContextAndDropAsync(logins);
        }
    }

    private async Task<InvalidOperationException> AssertProvisioningRejectedAsync(
        string applicationPassword,
        string platformPassword,
        string auditPassword,
        string contextCapability)
    {
        var loginSuffix = Guid.NewGuid().ToString("N")[..12];
        var logins = new[] { $"nk_cfg_app_{loginSuffix}", $"nk_cfg_platform_{loginSuffix}", $"nk_cfg_audit_{loginSuffix}" };
        var options = CreateOptions(logins, applicationPassword, platformPassword, auditPassword, contextCapability);
        try
        {
            return await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyProvisionerAsync(options));
        }
        finally
        {
            await RestoreFixtureContextAndDropAsync(logins);
        }
    }

    private DatabaseOptions CreateOptions(
        IReadOnlyList<string> logins,
        string applicationPassword,
        string platformPassword,
        string auditPassword,
        string contextCapability) => new()
        {
            MigrationConnectionString = database.DatabaseConnectionString,
            ApplicationConnectionString = RuntimeConnection(logins[0], applicationPassword),
            PlatformConnectionString = RuntimeConnection(logins[1], platformPassword),
            AuditConnectionString = RuntimeConnection(logins[2], auditPassword),
            ContextCapability = contextCapability
        };

    private string RuntimeConnection(string username, string password)
    {
        var builder = new NpgsqlConnectionStringBuilder(database.DatabaseConnectionString)
        {
            Username = username,
            Password = password,
            Pooling = false
        };
        return builder.ConnectionString;
    }

    private async Task ApplyProvisionerAsync(DatabaseOptions options)
    {
        await using var migrationDatabase = new MigrationDatabaseDataSource(database.DatabaseConnectionString);
        var provisioner = new RuntimeDatabaseLoginProvisioner(
            migrationDatabase,
            options,
            NullLogger<RuntimeDatabaseLoginProvisioner>.Instance);
        await provisioner.ApplyAsync(CancellationToken.None);
    }

    private async Task RestoreFixtureContextAndDropAsync(IEnumerable<string> logins)
    {
        var fixtureOptions = new DatabaseOptions
        {
            MigrationConnectionString = database.DatabaseConnectionString,
            ApplicationConnectionString = database.ApplicationConnectionString,
            PlatformConnectionString = database.PlatformConnectionString,
            AuditConnectionString = database.AuditConnectionString,
            ContextCapability = database.ContextCapability
        };
        await ApplyProvisionerAsync(fixtureOptions);

        await using var connection = new NpgsqlConnection(database.DatabaseConnectionString);
        await connection.OpenAsync();
        foreach (var login in logins)
        {
            var quotedLogin = new NpgsqlCommandBuilder().QuoteIdentifier(login);
            await using var command = new NpgsqlCommand($"DROP ROLE IF EXISTS {quotedLogin}", connection);
            await command.ExecuteNonQueryAsync();
        }
    }
}
