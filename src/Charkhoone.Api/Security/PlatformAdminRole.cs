using System.Security.Claims;
using System.Text.Json;

namespace Charkhoone.Api.Security;

public static class PlatformAdminRole
{
    public const string AuthorizationPolicy = "platform-admin";
    private const string RealmAccessClaim = "realm_access";
    private const string RoleName = "platform-admin";

    public static bool IsAssigned(ClaimsPrincipal principal)
    {
        foreach (var claim in principal.FindAll(RealmAccessClaim))
        {
            try
            {
                using var document = JsonDocument.Parse(claim.Value);
                if (!document.RootElement.TryGetProperty("roles", out var roles)
                    || roles.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                if (roles.EnumerateArray().Any(role =>
                        role.ValueKind == JsonValueKind.String
                        && string.Equals(role.GetString(), RoleName, StringComparison.Ordinal)))
                {
                    return true;
                }
            }
            catch (JsonException)
            {
                // A malformed or non-JSON role claim never grants access.
            }
        }

        return false;
    }
}
