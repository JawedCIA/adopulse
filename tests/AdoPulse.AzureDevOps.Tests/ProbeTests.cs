using System.Net;
using AdoPulse.AzureDevOps.Tests.Support;

namespace AdoPulse.AzureDevOps.Tests;

/// <summary>Criterion 8: the capability probe and what it reports.</summary>
public sealed class ProbeTests(MockAdoServer mock) : IClassFixture<MockAdoServer>
{
    private static readonly Uri _base = new("https://ado.example.local/tfs/");

    private static AdoClient Fake(Func<string, HttpResponseMessage> respond) => AdoClient.Create(
        new AdoConnection { BaseUrl = _base, AuthMode = AdoAuthMode.Pat, Secret = "x" },
        transport: new FakeAdo((request, _) => Task.FromResult(respond(request.RequestUri!.AbsolutePath))),
        hooks: new AdoClientHooks { Delay = (_, _) => Task.CompletedTask });

    [Fact]
    public async Task Against_the_mock_every_area_is_available()
    {
        using var client = AdoClient.Create(mock.Connection());

        var report = await CapabilityProbe.RunAsync(client, [MockAdoServer.Collection], TestContext.Current.CancellationToken);

        Assert.True(report.Succeeded);
        Assert.Equal(
            [("core", "available"), ("distributedTask", "available"), ("build", "available"), ("workItems", "available"), ("test", "available"), ("git", "available"), ("analytics", "available")],
            report.Areas.Select(area => (area.Area, area.Status)));
        Assert.Equal("Connected. 7 of 7 areas available.", report.Summary);
    }

    [Fact]
    public async Task A_wrong_pat_fails_the_probe_with_a_sign_in_message()
    {
        using var client = AdoClient.Create(mock.Connection(pat: "not-the-pat"));

        var report = await CapabilityProbe.RunAsync(client, [MockAdoServer.Collection], TestContext.Current.CancellationToken);

        Assert.False(report.Succeeded);
        Assert.Equal(AdoErrorKind.AuthFailed, report.Error);
        Assert.Equal("Sign-in to Azure DevOps failed. Check the account and its token or password.", report.Summary);
        Assert.Empty(report.Areas);
    }

    [Fact]
    public async Task An_unknown_collection_fails_the_probe_and_names_it()
    {
        using var client = AdoClient.Create(mock.Connection());

        var report = await CapabilityProbe.RunAsync(client, ["NoSuchCollection"], TestContext.Current.CancellationToken);

        Assert.False(report.Succeeded);
        Assert.Equal(AdoErrorKind.NotFound, report.Error);
        Assert.Equal("Collection 'NoSuchCollection' was not found.", report.Summary);
    }

    [Fact]
    public async Task A_forbidden_area_is_not_permitted_and_a_missing_one_not_available()
    {
        using var client = Fake(path => path.Contains("/distributedtask/", StringComparison.Ordinal)
            ? FakeAdo.Status(HttpStatusCode.Forbidden)
            : FakeAdo.Projects(1));

        var report = await CapabilityProbe.RunAsync(client, ["DefaultCollection"], TestContext.Current.CancellationToken);

        Assert.True(report.Succeeded);
        Assert.Equal(
            [("core", "available"), ("distributedTask", "notPermitted"), ("build", "available"), ("workItems", "available"), ("test", "available"), ("git", "available"), ("analytics", "available")],
            report.Areas.Select(area => (area.Area, area.Status)));
        Assert.Equal("Connected. 6 of 7 areas available.", report.Summary);

        using var missing = Fake(path => path.Contains("/distributedtask/", StringComparison.Ordinal)
            ? FakeAdo.Status(HttpStatusCode.NotFound)
            : FakeAdo.Projects(1));
        var second = await CapabilityProbe.RunAsync(missing, ["DefaultCollection"], TestContext.Current.CancellationToken);
        Assert.Equal("notAvailable", second.Areas.Single(area => area.Area == "distributedTask").Status);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "notPermitted")]
    [InlineData(HttpStatusCode.NotFound, "notAvailable")]
    public async Task Builds_are_checked_through_the_first_project(HttpStatusCode status, string expected)
    {
        var paths = new List<string>();
        using var client = Fake(path =>
        {
            paths.Add(path);
            return path.Contains("/_apis/build/", StringComparison.Ordinal) ? FakeAdo.Status(status) : FakeAdo.Projects(2);
        });

        var report = await CapabilityProbe.RunAsync(client, ["DefaultCollection"], TestContext.Current.CancellationToken);

        Assert.True(report.Succeeded);
        Assert.Equal(expected, report.Areas.Single(area => area.Area == "build").Status);
        Assert.Contains("/tfs/DefaultCollection/p0/_apis/build/builds", paths);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "notPermitted")]
    [InlineData(HttpStatusCode.NotFound, "notAvailable")]
    public async Task Work_items_are_checked_through_the_first_projects_types(HttpStatusCode status, string expected)
    {
        var paths = new List<string>();
        using var client = Fake(path =>
        {
            paths.Add(path);
            return path.Contains("/_apis/wit/", StringComparison.Ordinal) ? FakeAdo.Status(status) : FakeAdo.Projects(2);
        });

        var report = await CapabilityProbe.RunAsync(client, ["DefaultCollection"], TestContext.Current.CancellationToken);

        Assert.Equal(expected, report.Areas.Single(area => area.Area == "workItems").Status);
        Assert.Contains("/tfs/DefaultCollection/p0/_apis/wit/workitemtypes", paths);
    }

    [Fact]
    public async Task A_collection_without_projects_has_no_builds_to_check()
    {
        var paths = new List<string>();
        using var client = Fake(path =>
        {
            paths.Add(path);
            return FakeAdo.Projects(0);
        });

        var report = await CapabilityProbe.RunAsync(client, ["DefaultCollection"], TestContext.Current.CancellationToken);

        Assert.True(report.Succeeded);
        Assert.Equal("available", report.Areas.Single(area => area.Area == "build").Status);
        Assert.DoesNotContain(paths, path => path.Contains("/_apis/build/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_area_counts_as_available_only_when_every_collection_has_it()
    {
        using var client = Fake(path => path.Contains("/Second/_apis/distributedtask/", StringComparison.Ordinal)
            ? FakeAdo.Status(HttpStatusCode.Forbidden)
            : FakeAdo.Projects(1));

        var report = await CapabilityProbe.RunAsync(client, ["DefaultCollection", "Second"], TestContext.Current.CancellationToken);

        Assert.Equal("notPermitted", report.Areas.Single(area => area.Area == "distributedTask").Status);
    }

    [Fact]
    public async Task An_unreachable_server_fails_the_probe_with_the_kind_of_failure()
    {
        using var client = Fake(_ => FakeAdo.Status(HttpStatusCode.ServiceUnavailable));

        var report = await CapabilityProbe.RunAsync(client, ["DefaultCollection"], TestContext.Current.CancellationToken);

        Assert.False(report.Succeeded);
        Assert.Equal(AdoErrorKind.Unavailable, report.Error);
        Assert.StartsWith("Azure DevOps is not reachable", report.Summary, StringComparison.Ordinal);
    }
}
