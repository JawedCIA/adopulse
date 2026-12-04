using AdoPulse.AzureDevOps.Dtos;
using AdoPulse.AzureDevOps.Tests.Support;

namespace AdoPulse.AzureDevOps.Tests;

/// <summary>
/// F-067 criterion 2: environments and their deployment records, read from the documented 7.0 shapes (Environments -
/// List pages with $top, Environment Deployment Records - List with top, both with continuationToken).
/// </summary>
public sealed class EnvironmentsClientTests(MockAdoServer mock) : IClassFixture<MockAdoServer>
{
    private static readonly Uri _base = new("https://ado.example.local/tfs/");

    private static AdoClient Fake(FakeAdo fake) =>
        AdoClient.Create(new AdoConnection { BaseUrl = _base, AuthMode = AdoAuthMode.Pat, Secret = "x" }, transport: fake);

    [Fact]
    public async Task Environments_are_read_a_page_at_a_time_with_dollar_top()
    {
        var fake = new FakeAdo(
            () => FakeAdo.Json("{\"count\":1,\"value\":[{\"id\":4,\"name\":\"Production\",\"project\":{\"id\":\"aaaaaaaa-0000-0000-0000-000000000001\",\"name\":\"My Project\"}}]}", continuationToken: "p2"),
            () => FakeAdo.Json("{\"count\":1,\"value\":[{\"id\":5,\"name\":\"Dev\"}]}"));
        using var client = Fake(fake);

        var environments = await client.GetEnvironmentsAsync("Default Collection", "My Project", 50, TestContext.Current.CancellationToken);

        Assert.Equal([(4, "Production"), (5, "Dev")], environments.Select(environment => (environment.Id, environment.Name)));
        Assert.Equal("/tfs/Default%20Collection/My%20Project/_apis/distributedtask/environments", fake.Requests[0].RequestUri!.AbsolutePath);
        Assert.Contains("$top=50", Uri.UnescapeDataString(fake.Requests[0].RequestUri!.Query), StringComparison.Ordinal);
        Assert.Contains("continuationToken=p2", fake.Requests[1].RequestUri!.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Deployment_records_are_read_with_top_without_the_dollar_and_every_field_adopulse_keeps()
    {
        var fake = new FakeAdo(() => FakeAdo.Json(
            "{\"count\":1,\"value\":[{\"id\":9000000001,\"environmentId\":4,\"definition\":{\"id\":12,\"name\":\"Payments deploy\"}," +
            "\"owner\":{\"id\":345,\"name\":\"20261121.3\"},\"stageName\":\"Deploy to Production\",\"jobName\":\"Deploy\",\"result\":\"succeededWithIssues\"," +
            "\"queueTime\":\"2026-11-21T09:00:00Z\",\"startTime\":\"2026-11-21T09:01:00Z\",\"finishTime\":\"2026-11-21T09:11:00Z\"}," +
            "{\"id\":9000000000,\"environmentId\":4}]}"));
        using var client = Fake(fake);

        var records = new List<EnvironmentDeploymentRecord>();
        await foreach (var record in client.GetDeploymentRecordsAsync("Default Collection", "My Project", 4, 25, TestContext.Current.CancellationToken))
        {
            records.Add(record);
        }

        var first = records[0];
        Assert.Equal((9000000001L, 4, 12, "Payments deploy", 345, "Deploy to Production", "succeededWithIssues"),
            (first.Id, first.EnvironmentId, first.Definition!.Id, first.Definition.Name, first.Owner!.Id, first.StageName, first.Result));
        Assert.Equal((new DateTimeOffset(2026, 11, 21, 9, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 11, 21, 9, 1, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 11, 21, 9, 11, 0, TimeSpan.Zero)), (first.QueueTime, first.StartTime, first.FinishTime));
        Assert.Equal((null, null, null), (records[1].Result, records[1].FinishTime, records[1].Definition));
        var uri = Assert.Single(fake.Requests).RequestUri!;
        Assert.Equal("/tfs/Default%20Collection/My%20Project/_apis/distributedtask/environments/4/environmentdeploymentrecords", uri.AbsolutePath);
        Assert.Contains("top=25", uri.Query, StringComparison.Ordinal);
        Assert.DoesNotContain("$top", Uri.UnescapeDataString(uri.Query), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_mock_serves_environments_and_their_deployments_newest_first()
    {
        using var client = AdoClient.Create(mock.Connection());
        var token = TestContext.Current.CancellationToken;

        var environments = await client.GetEnvironmentsAsync(MockAdoServer.Collection, "Platform", 100, token);
        var records = new List<EnvironmentDeploymentRecord>();
        await foreach (var record in client.GetDeploymentRecordsAsync(MockAdoServer.Collection, "Platform", environments[2].Id, 10, token))
        {
            records.Add(record);
            if (records.Count == 15)
            {
                break;
            }
        }

        Assert.Equal(["Dev", "Test", "Production"], environments.Select(environment => environment.Name));
        Assert.Equal(15, records.Count);
        Assert.Equal(records.Select(record => record.Id).OrderDescending(), records.Select(record => record.Id));
        Assert.All(records, record => Assert.Equal("Deploy to Production", record.StageName));
    }

    [Fact]
    public async Task The_newest_deployment_records_are_one_request_even_when_the_server_offers_more()
    {
        var fake = new FakeAdo(
            () => FakeAdo.Json("{\"count\":1,\"value\":[{\"id\":9000000002,\"environmentId\":4,\"queueTime\":\"2026-11-21T09:40:00Z\"}]}", continuationToken: "p2"),
            () => FakeAdo.Json("{\"count\":0,\"value\":[]}"));
        using var client = Fake(fake);

        var records = await client.GetNewestDeploymentRecordsAsync("Default Collection", "My Project", 4, 25, TestContext.Current.CancellationToken);

        var record = Assert.Single(records);
        Assert.Equal((9000000002L, (DateTimeOffset?)null, (DateTimeOffset?)null), (record.Id, record.StartTime, record.FinishTime));
        var uri = Assert.Single(fake.Requests).RequestUri!;
        Assert.Equal("/tfs/Default%20Collection/My%20Project/_apis/distributedtask/environments/4/environmentdeploymentrecords", uri.AbsolutePath);
        Assert.Contains("top=25", uri.Query, StringComparison.Ordinal);
        Assert.DoesNotContain("$top", Uri.UnescapeDataString(uri.Query), StringComparison.Ordinal);
    }
}
