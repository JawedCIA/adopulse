namespace AdoPulse.Api.Auth;

/// <summary>The three app roles (docs/SECURITY.md). Admin includes Operator, which includes Viewer.</summary>
public static class AppRoles
{
    public const string Viewer = "Viewer";
    public const string Operator = "Operator";
    public const string Admin = "Admin";

    /// <summary>Claim type for app roles. Only <see cref="RoleClaimsTransformation"/> issues it.</summary>
    public const string ClaimType = "adopulse/role";

    /// <summary>Lowest to highest.</summary>
    public static IReadOnlyList<string> All { get; } = [Viewer, Operator, Admin];

    /// <summary>A role and every role below it.</summary>
    public static IEnumerable<string> Including(string role) => All.Take(IndexOf(role) + 1);

    public static bool IsKnown(string role) => All.Contains(role, StringComparer.Ordinal);

    private static int IndexOf(string role)
    {
        for (var index = 0; index < All.Count; index++)
        {
            if (string.Equals(All[index], role, StringComparison.Ordinal))
            {
                return index;
            }
        }
        throw new ArgumentOutOfRangeException(nameof(role), role, "Unknown role.");
    }
}
