namespace NkPlatform.ControlApi.Configuration;

public sealed class IdempotencyOptions
{
    public const string SectionName = "Idempotency";

    public int MaxRecordsPerTenant { get; init; }
}
