using Microsoft.Extensions.Options;
using Npgsql;
using System.Text;

namespace NkPlatform.ControlApi.Configuration;

public sealed class DatabaseOptionsValidator(bool migrationMode) : IValidateOptions<DatabaseOptions>
{
    public ValidateOptionsResult Validate(string? name, DatabaseOptions options)
    {
        var failures = DatabaseSecretPolicy.GetFailures(options, migrationMode);
        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }
}

public static class DatabaseSecretPolicy
{
    public const int MinimumSecretLength = 32;

    private static readonly string[] PlaceholderMarkers =
    [
        "replace_with",
        "replace-with",
        "placeholder",
        "example",
        "default",
        "change_me",
        "change-me",
        "changeme",
        "not_used",
        "not-used",
        "local_only_value",
        "local-only-value",
        "password123"
    ];

    public static IReadOnlyList<string> GetFailures(DatabaseOptions options, bool migrationMode)
    {
        var failures = new List<string>();
        var secrets = new List<ConfiguredSecret>();

        if (migrationMode)
        {
            AddConnectionSecret(
                "Database:MigrationConnectionString",
                options.MigrationConnectionString,
                failures,
                secrets);
        }
        else if (!string.IsNullOrWhiteSpace(options.MigrationConnectionString))
        {
            failures.Add("Database:MigrationConnectionString must be absent outside migration mode.");
        }

        AddConnectionSecret(
            "Database:ApplicationConnectionString",
            options.ApplicationConnectionString,
            failures,
            secrets);
        AddConnectionSecret(
            "Database:PlatformConnectionString",
            options.PlatformConnectionString,
            failures,
            secrets);
        AddConnectionSecret(
            "Database:AuditConnectionString",
            options.AuditConnectionString,
            failures,
            secrets);
        AddSecret("Database:ContextCapability", options.ContextCapability, failures, secrets);

        foreach (var duplicate in secrets
            .GroupBy(value => value.NormalizedValue, StringComparer.Ordinal)
            .Where(group => group.Count() > 1))
        {
            var fields = duplicate.Select(value => value.FieldName).OrderBy(value => value, StringComparer.Ordinal);
            failures.Add($"Configuration fields {string.Join(", ", fields)} must use pairwise-distinct secrets.");
        }

        return failures.Distinct(StringComparer.Ordinal).ToArray();
    }

    public static void ThrowIfInvalid(DatabaseOptions options, bool migrationMode)
    {
        var failures = GetFailures(options, migrationMode);
        if (failures.Count > 0)
        {
            throw new InvalidOperationException(string.Join(" ", failures));
        }
    }

    private static void AddConnectionSecret(
        string fieldName,
        string connectionString,
        ICollection<string> failures,
        ICollection<ConfiguredSecret> secrets)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            failures.Add($"{fieldName} is required.");
            return;
        }

        NpgsqlConnectionStringBuilder builder;
        try
        {
            builder = new NpgsqlConnectionStringBuilder(connectionString);
        }
        catch (Exception exception) when (exception is ArgumentException or FormatException)
        {
            failures.Add($"{fieldName} is malformed.");
            return;
        }

        if (string.IsNullOrWhiteSpace(builder.Host) ||
            string.IsNullOrWhiteSpace(builder.Database) ||
            string.IsNullOrWhiteSpace(builder.Username))
        {
            failures.Add($"{fieldName} must explicitly identify its host, database and login.");
        }

        AddSecret(fieldName, builder.Password ?? string.Empty, failures, secrets);
    }

    private static void AddSecret(
        string fieldName,
        string secret,
        ICollection<string> failures,
        ICollection<ConfiguredSecret> secrets)
    {
        if (string.IsNullOrWhiteSpace(secret))
        {
            failures.Add($"{fieldName} requires a non-empty secret.");
            return;
        }

        string canonicalValue;
        try
        {
            canonicalValue = secret.Normalize(NormalizationForm.FormKC);
        }
        catch (ArgumentException)
        {
            failures.Add($"{fieldName} does not satisfy the database-secret policy.");
            return;
        }

        secrets.Add(new ConfiguredSecret(fieldName, canonicalValue));
        var normalizedForMarkers = canonicalValue.ToLowerInvariant();
        if (canonicalValue.Length < MinimumSecretLength ||
            secret.Any(char.IsControl) ||
            !string.Equals(secret, secret.Trim(), StringComparison.Ordinal) ||
            canonicalValue.Distinct().Take(8).Count() < 8 ||
            PlaceholderMarkers.Any(normalizedForMarkers.Contains))
        {
            failures.Add($"{fieldName} does not satisfy the database-secret policy.");
        }
    }

    private sealed record ConfiguredSecret(string FieldName, string NormalizedValue);
}
