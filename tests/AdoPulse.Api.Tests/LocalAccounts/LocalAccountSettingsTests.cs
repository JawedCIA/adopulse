using Microsoft.Extensions.Options;

namespace AdoPulse.Api.Tests.LocalAccounts;

[Trait("Category", "Integration")]
public sealed class LocalAccountSettingsTests
{
    private static Task<Exception?> StartAsync(string key, string value) =>
        StartupProbe.StartAsync(new Dictionary<string, string?>
        {
            ["Auth:Mode"] = "LocalAccounts",
            [$"Auth:LocalAccounts:{key}"] = value,
        });

    [Fact]
    public async Task A_minimum_password_length_below_8_stops_startup()
    {
        var error = Assert.IsType<OptionsValidationException>(await StartAsync("MinimumPasswordLength", "7"));

        Assert.Contains("MinimumPasswordLength must be between 8 and 128", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_missing_blocklist_file_stops_startup()
    {
        var missing = Path.Combine(Path.GetTempPath(), $"adopulse-no-such-file-{Guid.NewGuid():N}.txt");

        var error = Assert.IsType<OptionsValidationException>(await StartAsync("BlockedPasswordsPath", missing));

        Assert.Contains("BlockedPasswordsPath points to a file that does not exist", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Lockout_and_session_settings_must_be_positive()
    {
        var error = Assert.IsType<OptionsValidationException>(await StartAsync("IdleTimeoutMinutes", "0"));

        Assert.Contains("IdleTimeoutMinutes must be at least 1", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LocalAccounts_starts_with_the_defaults()
    {
        Assert.Null(await StartupProbe.StartAsync(new Dictionary<string, string?> { ["Auth:Mode"] = "LocalAccounts" }));
    }
}
