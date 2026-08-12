using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace NkPlatform.ControlApi.Api;

public sealed record CanonicalCreateSiteRequest(string Name, string TimeZone, string RequestDigest);

public static class SiteCreateCanonicalizer
{
    private const string CanonicalVersion = "site.create.v1";

    public static CanonicalCreateSiteRequest Canonicalize(CreateSiteRequest request)
    {
        var name = request.Name.Trim().Normalize(NormalizationForm.FormC);
        var timeZone = (string.IsNullOrWhiteSpace(request.TimeZone) ? "Europe/London" : request.TimeZone.Trim())
            .Normalize(NormalizationForm.FormC);

        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("contract", CanonicalVersion);
            writer.WriteString("name", name);
            writer.WriteString("timeZone", timeZone);
            writer.WriteEndObject();
        }

        var digest = Convert.ToHexString(SHA256.HashData(buffer.WrittenSpan)).ToLowerInvariant();
        return new CanonicalCreateSiteRequest(name, timeZone, digest);
    }
}
