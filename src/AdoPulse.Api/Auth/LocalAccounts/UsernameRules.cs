using System.Text.RegularExpressions;

namespace AdoPulse.Api.Auth.LocalAccounts;

/// <summary>Usernames: 1-64 characters of letters, digits, '.', '_', '-', and '@'.</summary>
public static partial class UsernameRules
{
    public const int MaximumLength = 64;

    public static string? Problem(string? username) =>
        username is not null && Pattern().IsMatch(username)
            ? null
            : $"Use 1 to {MaximumLength} letters, digits, '.', '_', '-', or '@'.";

    [GeneratedRegex(@"^[A-Za-z0-9._@\-]{1,64}$")]
    private static partial Regex Pattern();
}
