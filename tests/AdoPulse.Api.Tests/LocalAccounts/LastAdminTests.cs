using AdoPulse.Api.Auth.LocalAccounts;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.Api.Tests.LocalAccounts;

/// <summary>
/// Through the API the caller is always an enabled Admin, so self-protection answers first; these
/// tests act as a non-user (as the command line does) to prove the last-Admin rule on its own.
/// </summary>
[Trait("Category", "Integration")]
public sealed class LastAdminTests : IDisposable
{
    private readonly LocalAccountsApi _api = new();

    public void Dispose() => _api.Dispose();

    private async Task<UserOutcome> ActAsync(Func<LocalAccountService, Task<UserOutcome>> action)
    {
        await using var scope = _api.Factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<LocalAccountService>());
    }

    [Theory]
    [InlineData("Operator", true)]
    [InlineData("Admin", false)]
    public async Task The_last_enabled_admin_cannot_be_demoted_or_disabled(string role, bool enabled)
    {
        var only = await _api.AddUserAsync("root", role: "Admin");

        var outcome = await ActAsync(accounts => accounts.UpdateAsync(
            only.Id, role, enabled, only.Version, actorId: null, "command-line", clientIp: null, TestContext.Current.CancellationToken));

        Assert.Contains("At least one enabled Admin", outcome.Refusal, StringComparison.Ordinal);
        Assert.Equal("Admin", (await _api.UserAsync("root")).Role);
    }

    [Fact]
    public async Task The_last_enabled_admin_cannot_be_deleted()
    {
        var only = await _api.AddUserAsync("root", role: "Admin");
        await _api.AddUserAsync("disabled-admin", role: "Admin", enabled: false);

        var outcome = await ActAsync(accounts => accounts.DeleteAsync(
            only.Id, only.Version, actorId: null, "command-line", clientIp: null, TestContext.Current.CancellationToken));

        Assert.NotNull(outcome.Refusal);
        Assert.NotNull(await _api.UserAsync("root"));
    }

    [Fact]
    public async Task An_admin_can_be_demoted_while_another_enabled_admin_remains()
    {
        var first = await _api.AddUserAsync("root", role: "Admin");
        await _api.AddUserAsync("second", role: "Admin");

        var outcome = await ActAsync(accounts => accounts.UpdateAsync(
            first.Id, "Viewer", enabled: true, first.Version, actorId: null, "command-line", clientIp: null, TestContext.Current.CancellationToken));

        Assert.Null(outcome.Refusal);
        Assert.Equal("Viewer", (await _api.UserAsync("root")).Role);
    }
}
