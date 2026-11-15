namespace AdoPulse.Data;

/// <summary>
/// A local account for Auth:Mode LocalAccounts (docs/SECURITY.md, Local accounts). Holds a password
/// hash, never a password.
/// </summary>
public sealed class AppUser
{
    public Guid Id { get; set; }

    /// <summary>Unique, case-insensitively.</summary>
    public required string Username { get; set; }

    /// <summary>ASP.NET Core PasswordHasher output (PBKDF2). Never returned by the API.</summary>
    public required string PasswordHash { get; set; }

    /// <summary>The highest role: Viewer, Operator, or Admin. A role includes the roles below it.</summary>
    public required string Role { get; set; }

    public bool Enabled { get; set; }

    /// <summary>Set when an Admin creates the user or resets the password.</summary>
    public bool MustChangePassword { get; set; }

    /// <summary>Consecutive failed sign-ins since the last success or lockout.</summary>
    public int FailedSignInCount { get; set; }

    public DateTimeOffset? LockoutEnd { get; set; }

    /// <summary>Changes on any security-relevant change; sessions carrying an older stamp end.</summary>
    public Guid SecurityStamp { get; set; }

    /// <summary>Changes on every Admin edit; a stale value means someone else saved first.</summary>
    public Guid Version { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public DateTimeOffset? LastSignInAt { get; set; }
}
