using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace NkPlatform.ControlApi.Api;

public sealed record CanonicalMembershipRemovalRequest(
    Guid MembershipId,
    Guid? UserIdentityId,
    string RequestDigest);

public static class MembershipRemovalCanonicalizer
{
    public const string Contract = "membership.remove.v1";

    public static CanonicalMembershipRemovalRequest Canonicalize(
        Guid membershipId,
        Guid? userIdentityId)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = false }))
        {
            writer.WriteStartObject();
            writer.WriteString("contract", Contract);
            writer.WriteString("membershipId", membershipId);
            if (userIdentityId is Guid userId)
            {
                writer.WriteString("userIdentityId", userId);
            }
            else
            {
                writer.WriteNull("userIdentityId");
            }

            writer.WriteEndObject();
        }

        var digest = Convert.ToHexStringLower(SHA256.HashData(stream.ToArray()));
        return new CanonicalMembershipRemovalRequest(membershipId, userIdentityId, digest);
    }
}
