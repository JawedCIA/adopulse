namespace AdoPulse.Api.Auth;

/// <summary>Section Auth. Validated at startup by <see cref="AuthOptionsValidator"/>.</summary>
public sealed class AuthOptions
{
    public const string SectionName = "Auth";

    /// <summary><see cref="AuthModes.Negotiate"/>, <see cref="AuthModes.LocalAccounts"/>, or <see cref="AuthModes.DevelopmentLocal"/>.</summary>
    public string? Mode { get; set; }

    /// <summary>Groups (names like DOMAIN\Group, or SIDs) that grant each role, matched case-insensitively.</summary>
    public RoleGroups Roles { get; set; } = new();

    public DevelopmentUser DevelopmentUser { get; set; } = new();
}
