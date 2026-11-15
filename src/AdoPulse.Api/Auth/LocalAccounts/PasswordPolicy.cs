namespace AdoPulse.Api.Auth.LocalAccounts;

/// <summary>
/// Password rules for local accounts. An air-gapped install cannot ask a breach service, so besides
/// length the rules refuse passwords built from the username, a single repeated character, and any
/// password in an optional blocklist file. Messages never repeat the password.
/// </summary>
public sealed class PasswordPolicy
{
    public const int MaximumLength = 128;

    private readonly int _minimumLength;
    private readonly HashSet<string> _blocked;

    public PasswordPolicy(int minimumLength, IEnumerable<string> blocked)
    {
        _minimumLength = Math.Max(minimumLength, LocalAccountOptions.MinimumPasswordLengthFloor);
        _blocked = new HashSet<string>(blocked.Select(entry => entry.Trim()).Where(entry => entry.Length > 0), StringComparer.OrdinalIgnoreCase);
    }

    public int MinimumLength => _minimumLength;

    /// <summary>Builds the policy from settings, reading the blocklist file when one is configured.</summary>
    public static PasswordPolicy Create(LocalAccountOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var blocked = string.IsNullOrWhiteSpace(options.BlockedPasswordsPath) ? [] : File.ReadAllLines(options.BlockedPasswordsPath);
        return new PasswordPolicy(options.MinimumPasswordLength, blocked);
    }

    /// <summary>The problems with <paramref name="password"/> for <paramref name="username"/>; empty when it is acceptable.</summary>
    public IReadOnlyList<string> Check(string? password, string? username)
    {
        var problems = new List<string>();
        password ??= "";
        if (password.Length < _minimumLength)
        {
            problems.Add($"Use at least {_minimumLength} characters.");
        }
        if (password.Length > MaximumLength)
        {
            problems.Add($"Use at most {MaximumLength} characters.");
        }
        if (!string.IsNullOrWhiteSpace(username) && password.Contains(username.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            problems.Add("Do not include your username.");
        }
        if (password.Length > 0 && password.All(character => character == password[0]))
        {
            problems.Add("Do not repeat a single character.");
        }
        if (_blocked.Contains(password))
        {
            problems.Add("This password is on the list of passwords that are not allowed. Choose another.");
        }
        return problems;
    }
}
