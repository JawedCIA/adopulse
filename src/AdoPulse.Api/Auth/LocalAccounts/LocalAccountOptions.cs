namespace AdoPulse.Api.Auth.LocalAccounts;

/// <summary>Auth:LocalAccounts settings (docs/SECURITY.md, Local accounts).</summary>
public sealed class LocalAccountOptions
{
    public const string SectionName = "Auth:LocalAccounts";

    /// <summary>The lowest minimum length the app accepts.</summary>
    public const int MinimumPasswordLengthFloor = 8;

    public int MinimumPasswordLength { get; set; } = 12;

    /// <summary>Optional file of passwords to refuse, one per line, compared case-insensitively.</summary>
    public string? BlockedPasswordsPath { get; set; }

    /// <summary>Consecutive failed sign-ins that lock the account.</summary>
    public int MaxFailedSignIns { get; set; } = 5;

    public int LockoutMinutes { get; set; } = 15;

    /// <summary>The session ends after this long without a request.</summary>
    public int IdleTimeoutMinutes { get; set; } = 30;

    /// <summary>The session ends this long after sign-in, however active it is.</summary>
    public int AbsoluteLifetimeHours { get; set; } = 12;

    /// <summary>Sign-in attempts allowed per client IP in each window.</summary>
    public int SignInPermitLimit { get; set; } = 10;

    public int SignInWindowSeconds { get; set; } = 60;
}
