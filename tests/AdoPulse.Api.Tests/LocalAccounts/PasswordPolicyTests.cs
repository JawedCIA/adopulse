using AdoPulse.Api.Auth.LocalAccounts;

namespace AdoPulse.Api.Tests.LocalAccounts;

public sealed class PasswordPolicyTests : IDisposable
{
    private const string Strong = "correct horse battery staple";
    private readonly string _folder = Directory.CreateTempSubdirectory("adopulse-blocklist-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static PasswordPolicy Policy(int minimum = 12, IEnumerable<string>? blocked = null) =>
        new(minimum, blocked ?? []);

    [Fact]
    public void A_long_unrelated_password_passes()
    {
        Assert.Empty(Policy().Check(Strong, "alice"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("elevenchars")]
    public void Passwords_shorter_than_the_minimum_are_rejected(string? password)
    {
        Assert.Contains(Policy().Check(password, "alice"), message => message.Contains("at least 12", StringComparison.Ordinal));
    }

    [Fact]
    public void Exactly_the_minimum_length_passes()
    {
        Assert.Empty(Policy().Check("twelve-chars", "alice"));
    }

    [Fact]
    public void Passwords_longer_than_128_characters_are_rejected()
    {
        Assert.Contains(Policy().Check(new string('x', 120) + "abcdefghi", "alice"),
            message => message.Contains("at most 128", StringComparison.Ordinal));
        Assert.Empty(Policy().Check(new string('x', 119) + "abcdefghi", "alice"));
    }

    [Theory]
    [InlineData("alice-is-my-name")]
    [InlineData("my-ALICE-password")]
    public void Passwords_containing_the_username_are_rejected(string password)
    {
        Assert.Contains(Policy().Check(password, "Alice"), message => message.Contains("username", StringComparison.Ordinal));
    }

    [Fact]
    public void One_repeated_character_is_rejected()
    {
        Assert.Contains(Policy().Check("aaaaaaaaaaaaaaaa", "alice"), message => message.Contains("repeat", StringComparison.Ordinal));
    }

    [Fact]
    public void Blocked_passwords_are_rejected_regardless_of_case()
    {
        var policy = Policy(blocked: ["Summer2026!Summer"]);

        Assert.NotEmpty(policy.Check("summer2026!summer", "alice"));
        Assert.Empty(policy.Check(Strong, "alice"));
    }

    [Fact]
    public void The_blocklist_file_has_one_password_per_line_and_ignores_blank_lines()
    {
        var path = Path.Combine(_folder, "blocked.txt");
        File.WriteAllLines(path, ["first-blocked-one", "", "  second-blocked-one  "]);

        var policy = PasswordPolicy.Create(new LocalAccountOptions { BlockedPasswordsPath = path });

        Assert.NotEmpty(policy.Check("FIRST-BLOCKED-ONE", "alice"));
        Assert.NotEmpty(policy.Check("second-blocked-one", "alice"));
        Assert.Empty(policy.Check(Strong, "alice"));
    }

    [Fact]
    public void A_configured_minimum_applies()
    {
        Assert.NotEmpty(Policy(minimum: 16).Check("fifteen-chars-x", "alice"));
        Assert.Empty(Policy(minimum: 16).Check("sixteen-chars-xy", "alice"));
    }

    [Fact]
    public void Messages_never_repeat_the_password()
    {
        const string Candidate = "alice-sentinel-value";

        var messages = Policy(blocked: [Candidate]).Check(Candidate, "alice");

        Assert.NotEmpty(messages);
        Assert.All(messages, message => Assert.DoesNotContain("sentinel", message, StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("alice")]
    [InlineData("first.last")]
    [InlineData("ops_admin-2")]
    [InlineData("someone@example.local")]
    public void Valid_usernames_pass(string username)
    {
        Assert.Null(UsernameRules.Problem(username));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("has space")]
    [InlineData("DOMAIN\\user")]
    [InlineData("<script>")]
    public void Invalid_usernames_are_rejected(string? username)
    {
        Assert.NotNull(UsernameRules.Problem(username));
    }

    [Fact]
    public void Usernames_longer_than_64_characters_are_rejected()
    {
        Assert.NotNull(UsernameRules.Problem(new string('a', 65)));
        Assert.Null(UsernameRules.Problem(new string('a', 64)));
    }
}
