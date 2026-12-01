using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AdoPulse.Api.Tests.Connections;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.Api.Tests.Ops;

/// <summary>
/// F-076 criterion 2: Admins set how many commits in 6 months make a team project active (default 5), with a
/// version (409 when another Admin saved first), a field error out of range, and an audit entry.
/// </summary>
[Trait("Category", "Integration")]
public sealed class InventorySettingsEndpointTests : IDisposable
{
    private const string Path = "/api/admin/inventory/settings";
    private readonly TestApi _api = new();

    public void Dispose() => _api.Dispose();

    private static async Task<JsonElement> GetAsync(HttpClient client)
    {
        using var response = await client.GetAsync(Path, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await TestApi.BodyAsync(response)).RootElement.Clone();
    }

    [Fact]
    public async Task Admins_read_the_default_and_save_a_new_threshold_with_an_audit_entry()
    {
        using var admin = _api.AdminClient();
        var before = await GetAsync(admin);
        Assert.Equal(5, before.GetProperty("activeCommitThreshold").GetInt32());

        using var saved = await admin.PutAsJsonAsync(Path,
            new { version = before.GetProperty("version").GetString(), activeCommitThreshold = 12 }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var after = await GetAsync(admin);
        Assert.Equal(12, after.GetProperty("activeCommitThreshold").GetInt32());
        Assert.NotEqual(before.GetProperty("version").GetString(), after.GetProperty("version").GetString());
        await using var scope = _api.Factory.Services.CreateAsyncScope();
        var audit = await scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>().AuditEntries.AsNoTracking()
            .SingleAsync(entry => entry.Action == "inventorySettings.update", TestContext.Current.CancellationToken);
        Assert.Contains("12", audit.Details, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_save_from_an_old_version_is_refused_with_409()
    {
        using var admin = _api.AdminClient();
        var loaded = (await GetAsync(admin)).GetProperty("version").GetString();
        using var first = await admin.PutAsJsonAsync(Path, new { version = loaded, activeCommitThreshold = 7 }, TestContext.Current.CancellationToken);

        using var second = await admin.PutAsJsonAsync(Path, new { version = loaded, activeCommitThreshold = 9 }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal(7, (await GetAsync(admin)).GetProperty("activeCommitThreshold").GetInt32());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1001)]
    public async Task A_threshold_out_of_range_is_a_field_error(int threshold)
    {
        using var admin = _api.AdminClient();
        var loaded = (await GetAsync(admin)).GetProperty("version").GetString();

        using var response = await admin.PutAsJsonAsync(Path, new { version = loaded, activeCommitThreshold = threshold }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("\"activeCommitThreshold\"", await TestApi.BodyAsync(response), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Only_admins_may_read_or_change_it_and_changes_need_the_antiforgery_header()
    {
        using var viewer = _api.Factory.CreateClientAs("victor", ConnectionApi.Viewers);
        using var noHeader = _api.Factory.CreateClientAs("alice", ConnectionApi.Admins);

        using var read = await viewer.GetAsync(Path, TestContext.Current.CancellationToken);
        using var write = await noHeader.PutAsJsonAsync(Path, new { version = "x", activeCommitThreshold = 3 }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, read.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, write.StatusCode);
    }
}
