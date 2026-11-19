using System.Net;
using AdoPulse.AzureDevOps.Tests.Support;

namespace AdoPulse.AzureDevOps.Tests;

/// <summary>F-042 criteria 1 and 3: test runs from Runs - Query, flaky tests from Analytics, and the probe's test area.</summary>
public sealed class TestRunsClientTests(MockAdoServer mock) : IClassFixture<MockAdoServer>
{
    private static readonly Uri _base = new("https://ado.example.local/tfs/");

    private static (AdoClient Client, FakeAdo Fake) Fake(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var fake = new FakeAdo((request, _) => Task.FromResult(respond(request)));
        var client = AdoClient.Create(
            new AdoConnection { BaseUrl = _base, AuthMode = AdoAuthMode.Pat, Secret = "x" },
            transport: fake,
            hooks: new AdoClientHooks { Delay = (_, _) => Task.CompletedTask });
        return (client, fake);
    }

    private static async Task<string> FirstProjectAsync(AdoClient client) =>
        (await client.GetProjectsAsync(MockAdoServer.Collection, 10, TestContext.Current.CancellationToken)
            .FirstAsync(TestContext.Current.CancellationToken)).Name!;

    [Fact]
    public async Task Test_runs_of_a_week_are_read_from_the_mock_with_their_counts_and_build()
    {
        using var client = AdoClient.Create(mock.Connection());
        var project = await FirstProjectAsync(client);
        var now = DateTimeOffset.UtcNow;

        var runs = await client.QueryTestRunsAsync(MockAdoServer.Collection, project, now.AddDays(-7), now, TestContext.Current.CancellationToken)
            .ToListAsync(TestContext.Current.CancellationToken);

        Assert.NotEmpty(runs);
        Assert.All(runs, run =>
        {
            Assert.True(run.Id > 0);
            Assert.True(run.IsAutomated);
            Assert.Equal("Completed", run.State);
            Assert.True(int.TryParse(run.Build?.Id, out _));
            Assert.True(run.PipelineReference?.PipelineId > 0);
            Assert.Equal(run.TotalTests, run.PassedTests + run.UnanalyzedTests + run.NotApplicableTests + run.IncompleteTests);
            Assert.NotNull(run.CompletedDate);
            Assert.NotNull(run.LastUpdatedDate);
        });
    }

    [Fact]
    public async Task Runs_query_sends_the_window_and_pages_of_100_and_follows_the_continuation_token()
    {
        var (client, fake) = Fake(request => request.RequestUri!.Query.Contains("continuationToken=abc", StringComparison.Ordinal)
            ? FakeAdo.Json("{\"count\":1,\"value\":[{\"id\":2,\"totalTests\":1,\"passedTests\":1}]}")
            : FakeAdo.Json("{\"count\":1,\"value\":[{\"id\":1,\"totalTests\":1,\"passedTests\":1}]}", continuationToken: "abc"));
        using (client)
        {
            var since = new DateTimeOffset(2026, 11, 12, 8, 0, 0, TimeSpan.Zero);
            var runs = await client.QueryTestRunsAsync("DefaultCollection", "Pay ments", since, since.AddDays(7), TestContext.Current.CancellationToken)
                .ToListAsync(TestContext.Current.CancellationToken);

            Assert.Equal([1, 2], runs.Select(run => run.Id));
        }
        var first = fake.Requests[0].RequestUri!;
        Assert.Equal("/tfs/DefaultCollection/Pay%20ments/_apis/test/runs", first.AbsolutePath);
        Assert.Contains("minLastUpdatedDate=2026-11-12T08%3A00%3A00.0000000Z", first.Query, StringComparison.Ordinal);
        Assert.Contains("maxLastUpdatedDate=2026-11-19T08%3A00%3A00.0000000Z", first.Query, StringComparison.Ordinal);
        Assert.Contains("isAutomated=true", first.Query, StringComparison.Ordinal);
        Assert.Contains("%24top=100", first.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_window_over_seven_days_is_refused_before_any_request()
    {
        var (client, fake) = Fake(_ => FakeAdo.Json("{\"count\":0,\"value\":[]}"));
        using (client)
        {
            var since = DateTimeOffset.UtcNow.AddDays(-8);
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () =>
                await client.QueryTestRunsAsync("DefaultCollection", "Platform", since, DateTimeOffset.UtcNow, TestContext.Current.CancellationToken)
                    .ToListAsync(TestContext.Current.CancellationToken));
        }
        Assert.Empty(fake.Requests);
    }

    [Fact]
    public async Task Flaky_tests_come_from_the_mocks_analytics_with_pipeline_test_and_counts()
    {
        using var client = AdoClient.Create(mock.Connection());
        var project = await FirstProjectAsync(client);

        var flaky = await client.GetFlakyTestsAsync(MockAdoServer.Collection, project, DateTimeOffset.UtcNow.AddDays(-7), TestContext.Current.CancellationToken);

        Assert.NotEmpty(flaky);
        Assert.All(flaky, row =>
        {
            Assert.False(string.IsNullOrEmpty(row.Pipeline?.PipelineName));
            Assert.False(string.IsNullOrEmpty(row.Test?.TestName));
            Assert.False(string.IsNullOrEmpty(row.Test?.ContainerName));
            Assert.True(row.ResultPassCount > 0 && row.ResultFailCount > 0);
        });
    }

    [Fact]
    public async Task The_flaky_query_is_the_documented_form_on_v4_preview_from_the_given_day()
    {
        var (client, fake) = Fake(_ => FakeAdo.Json("{\"value\":[]}"));
        using (client)
        {
            await client.GetFlakyTestsAsync("DefaultCollection", "Platform", new DateTimeOffset(2026, 11, 12, 23, 30, 0, TimeSpan.FromHours(-5)), TestContext.Current.CancellationToken);
        }
        var uri = Assert.Single(fake.Requests).RequestUri!;
        Assert.Equal("/tfs/DefaultCollection/Platform/_odata/v4.0-preview/TestResultsDaily", uri.AbsolutePath);
        var apply = Uri.UnescapeDataString(uri.Query);
        // The day is taken in UTC: 23:30 at -05:00 is the 13th.
        Assert.StartsWith("?$apply=filter(Workflow eq 'Build' and DateSK ge 20261113)/groupby((Pipeline/PipelineName, Test/TestName, Test/ContainerName), ", apply, StringComparison.Ordinal);
        Assert.EndsWith("/filter(ResultPassCount gt 0 and ResultFailCount gt 0)", apply, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "notPermitted")]
    [InlineData(HttpStatusCode.NotFound, "notAvailable")]
    public async Task The_probe_checks_tests_through_the_first_projects_runs(HttpStatusCode status, string expected)
    {
        var paths = new List<string>();
        var (client, _) = Fake(request =>
        {
            paths.Add(request.RequestUri!.PathAndQuery);
            return request.RequestUri.AbsolutePath.EndsWith("/_apis/test/runs", StringComparison.Ordinal) ? FakeAdo.Status(status) : FakeAdo.Projects(2);
        });
        using (client)
        {
            var report = await CapabilityProbe.RunAsync(client, ["DefaultCollection"], TestContext.Current.CancellationToken);

            Assert.Equal(expected, report.Areas.Single(area => area.Area == "test").Status);
        }
        Assert.Contains(paths, path => path.StartsWith("/tfs/DefaultCollection/p0/_apis/test/runs?%24top=1", StringComparison.Ordinal));
    }
}
