using System.Security.Claims;
using System.Security.Principal;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace AdoPulse.Api.Auth;

/// <summary>
/// Turns the signed-in user's groups into app roles, using Auth:Roles. Groups come as SIDs
/// (Windows) or names (role claims, as Kerberos with LDAP on Linux reports them); both match
/// case-insensitively. Each granted role brings the roles below it. Any incoming app-role claim
/// is discarded first, so roles can only come from this mapping.
/// </summary>
public sealed class RoleClaimsTransformation(IOptionsMonitor<AuthOptions> options) : IClaimsTransformation
{
    public Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);
        if (principal.Identity is not ClaimsIdentity { IsAuthenticated: true } identity
            || identity.HasClaim(claim => claim.Type == AppRoles.ClaimType && claim.Issuer == Issuer))
        {
            return Task.FromResult(principal);
        }

        foreach (var foreign in identity.FindAll(AppRoles.ClaimType).ToList())
        {
            identity.RemoveClaim(foreign);
        }

        var groups = Groups(identity);
        var mapping = options.CurrentValue.Roles;
        var granted = new HashSet<string>(StringComparer.Ordinal);
        Grant(granted, AppRoles.Viewer, mapping.Viewer, groups);
        Grant(granted, AppRoles.Operator, mapping.Operator, groups);
        Grant(granted, AppRoles.Admin, mapping.Admin, groups);

        foreach (var role in AppRoles.All.Where(granted.Contains))
        {
            identity.AddClaim(new Claim(AppRoles.ClaimType, role, ClaimValueTypes.String, Issuer));
        }
        return Task.FromResult(principal);
    }

    private const string Issuer = "AdoPulse";

    private static void Grant(HashSet<string> granted, string role, IList<string> configured, HashSet<string> groups)
    {
        if (configured.Any(groups.Contains))
        {
            foreach (var implied in AppRoles.Including(role))
            {
                granted.Add(implied);
            }
        }
    }

    private static HashSet<string> Groups(ClaimsIdentity identity)
    {
        var groups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var claim in identity.Claims)
        {
            if (claim.Type is ClaimTypes.GroupSid or ClaimTypes.Role or "groups")
            {
                groups.Add(claim.Value);
            }
        }

        // On Windows, also match DOMAIN\Group names for the user's group SIDs.
        if (OperatingSystem.IsWindows() && identity is WindowsIdentity { Groups: { } windowsGroups })
        {
            foreach (var reference in windowsGroups)
            {
                try
                {
                    groups.Add(reference.Translate(typeof(NTAccount)).Value);
                }
                catch (IdentityNotMappedException)
                {
                    // A SID without a name (deleted group, other forest): the SID itself still matches.
                }
            }
        }
        return groups;
    }
}
