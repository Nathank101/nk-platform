using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using NkPlatform.ControlApi.Data;

namespace NkPlatform.ControlApi.Authentication;

public static class Policies
{
    public const string PlatformAdministrator = "platform:administrator";
}

public sealed class PlatformAdministratorRequirement : IAuthorizationRequirement;

public sealed class PlatformAdministratorHandler(AccessService accessService)
    : AuthorizationHandler<PlatformAdministratorRequirement>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        PlatformAdministratorRequirement requirement)
    {
        var subject = context.User.FindFirstValue("sub") ?? context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!string.IsNullOrWhiteSpace(subject) &&
            await accessService.IsPlatformAdministratorAsync(subject, CancellationToken.None))
        {
            context.Succeed(requirement);
        }
    }
}
