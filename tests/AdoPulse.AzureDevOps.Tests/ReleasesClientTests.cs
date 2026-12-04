using AdoPulse.AzureDevOps.Tests.Support;

namespace AdoPulse.AzureDevOps.Tests;

/// <summary>
/// F-067 (classic Release): release pipelines with their stages, and deployments by start time, read from the
/// documented 7.0 shapes (Definitions - List with $expand=Environments; Deployments - List).
/// </summary>
public sealed class ReleasesClientTests(MockAdoServer mock) : IClassFixture<MockAdoServer>
{
    private static readonly Uri _base = new("https://ado.example.local/tfs/");

    private static AdoClient Fake(FakeAdo fake) =>
        AdoClient.Create(new AdoConnection { BaseUrl = _base, AuthMode = AdoAuthMode.Pat, Secret = "x" }, transport: fake);

    [Fact]
    public async Task Release_pipelines_are_read_with_their_stages()
    {
        var fake = new FakeAdo(() => FakeAdo.Json(
            "{\"count\":1,\"value\":[{\"id\":7,\"name\":\"Payments Release\",\"environments\":[{\"id\":43,\"name\":\"PROD\",\"rank\":2},{\"id\":42,\"name\":\"Dev\",\"rank\":1}]}]}"));
        using var client = Fake(fake);

        var definitions = await client.GetReleaseDefinitionsAsync("Default Collection", "My Project", TestContext.Current.CancellationToken);

        var definition = Assert.Single(definitions);
        Assert.Equal((7, "Payments Release"), (definition.Id, definition.Name));
        Assert.Equal([(43, "PROD", 2), (42, "Dev", 1)], definition.Environments!.Select(stage => (stage.Id, stage.Name!, stage.Rank)));
        var uri = Assert.Single(fake.Requests).RequestUri!;
        Assert.Equal("/tfs/Default%20Collection/My%20Project/_apis/release/definitions", uri.AbsolutePath);
        Assert.Contains("$expand=Environments", Uri.UnescapeDataString(uri.Query), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Deployments_are_read_oldest_first_from_a_start_time_with_every_field_adopulse_keeps()
    {
        var fake = new FakeAdo(() => FakeAdo.Json(
            "{\"count\":2,\"value\":[{\"id\":79,\"definitionEnvironmentId\":43,\"attempt\":2,\"deploymentStatus\":\"partiallySucceeded\"," +
            "\"operationStatus\":\"PhasePartiallySucceeded\",\"releaseDefinition\":{\"id\":7,\"name\":\"Payments Release\"}," +
            "\"releaseEnvironment\":{\"id\":120,\"name\":\"PROD\"},\"release\":{\"id\":30,\"name\":\"Release-30\"}," +
            "\"queuedOn\":\"2026-11-21T09:00:00Z\",\"startedOn\":\"2026-11-21T09:01:00Z\",\"completedOn\":\"2026-11-21T09:11:00Z\"}," +
            "{\"id\":80,\"definitionEnvironmentId\":43,\"deploymentStatus\":\"inProgress\",\"startedOn\":\"2026-11-21T09:30:00Z\"}]}"));
        using var client = Fake(fake);

        var deployments = await client.GetReleaseDeploymentsAsync("Default Collection", "My Project",
            new DateTimeOffset(2026, 11, 20, 9, 0, 0, TimeSpan.Zero), 100, TestContext.Current.CancellationToken);

        var first = deployments[0];
        Assert.Equal((79, 43, 2, "partiallySucceeded", 7, "Payments Release", "PROD", "Release-30"),
            (first.Id, first.DefinitionEnvironmentId, first.Attempt, first.DeploymentStatus, first.ReleaseDefinition!.Id, first.ReleaseDefinition.Name,
            first.ReleaseEnvironment!.Name, first.Release!.Name));
        Assert.Equal((new DateTimeOffset(2026, 11, 21, 9, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 11, 21, 9, 1, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 11, 21, 9, 11, 0, TimeSpan.Zero)), (first.QueuedOn, first.StartedOn, first.CompletedOn));
        Assert.Null(deployments[1].CompletedOn);
        var uri = Assert.Single(fake.Requests).RequestUri!;
        Assert.Equal("/tfs/Default%20Collection/My%20Project/_apis/release/deployments", uri.AbsolutePath);
        var query = Uri.UnescapeDataString(uri.Query);
        Assert.Contains("queryOrder=ascending", query, StringComparison.Ordinal);
        Assert.Contains("minStartedTime=2026-11-20T09:00:00.0000000Z", query, StringComparison.Ordinal);
        Assert.Contains("$top=100", query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_mock_serves_a_release_pipeline_and_its_deployments_oldest_first()
    {
        using var client = AdoClient.Create(mock.Connection());
        var token = TestContext.Current.CancellationToken;

        var definitions = await client.GetReleaseDefinitionsAsync(MockAdoServer.Collection, "Payments", token);
        var deployments = await client.GetReleaseDeploymentsAsync(MockAdoServer.Collection, "Payments", DateTimeOffset.UtcNow.AddDays(-2), 30, token);

        Assert.Equal(["Dev", "Test", "Production"], Assert.Single(definitions).Environments!.Select(stage => stage.Name));
        Assert.Equal(30, deployments.Count);
        Assert.Equal(deployments.Select(deployment => deployment.StartedOn).Order(), deployments.Select(deployment => deployment.StartedOn));
        Assert.Empty(await client.GetReleaseDefinitionsAsync(MockAdoServer.Collection, "Platform", token));
    }

    [Fact]
    public async Task Active_deployments_are_one_page_newest_first_by_status_with_the_operation_status()
    {
        var fake = new FakeAdo(() => FakeAdo.Json(
            "{\"count\":1,\"value\":[{\"id\":81,\"definitionEnvironmentId\":44,\"deploymentStatus\":\"notDeployed\",\"operationStatus\":\"QueuedForAgent\"," +
            "\"queuedOn\":\"2026-11-21T09:40:00Z\"}]}"));
        using var client = Fake(fake);
        var token = TestContext.Current.CancellationToken;

        var waiting = await client.GetActiveReleaseDeploymentsAsync("Default Collection", "My Project", "notDeployed",
            new DateTimeOffset(2026, 11, 20, 9, 0, 0, TimeSpan.Zero), 100, token);
        await client.GetActiveReleaseDeploymentsAsync("Default Collection", "My Project", "inProgress", null, 100, token);

        var deployment = Assert.Single(waiting);
        Assert.Equal((81, "notDeployed", "QueuedForAgent", (DateTimeOffset?)null), (deployment.Id, deployment.DeploymentStatus, deployment.OperationStatus, deployment.StartedOn));
        Assert.Equal(2, fake.Requests.Count);
        var first = Uri.UnescapeDataString(fake.Requests[0].RequestUri!.Query);
        var second = Uri.UnescapeDataString(fake.Requests[1].RequestUri!.Query);
        Assert.Equal("/tfs/Default%20Collection/My%20Project/_apis/release/deployments", fake.Requests[0].RequestUri!.AbsolutePath);
        Assert.Contains("deploymentStatus=notDeployed", first, StringComparison.Ordinal);
        Assert.Contains("minModifiedTime=2026-11-20T09:00:00.0000000Z", first, StringComparison.Ordinal);
        Assert.Contains("queryOrder=descending", first, StringComparison.Ordinal);
        Assert.Contains("$top=100", first, StringComparison.Ordinal);
        Assert.Contains("deploymentStatus=inProgress", second, StringComparison.Ordinal);
        Assert.DoesNotContain("minModifiedTime", second, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_mock_serves_active_deployments_by_status()
    {
        using var client = AdoClient.Create(mock.Connection());
        var token = TestContext.Current.CancellationToken;

        var running = await client.GetActiveReleaseDeploymentsAsync(MockAdoServer.Collection, "Payments", "inProgress", null, 100, token);
        var notDeployed = await client.GetActiveReleaseDeploymentsAsync(MockAdoServer.Collection, "Payments", "notDeployed", DateTimeOffset.UtcNow.AddDays(-30), 100, token);

        Assert.All(running, deployment => Assert.Equal("inProgress", deployment.DeploymentStatus));
        Assert.All(notDeployed, deployment => Assert.Equal("notDeployed", deployment.DeploymentStatus));
        Assert.All(notDeployed, deployment => Assert.False(string.IsNullOrEmpty(deployment.OperationStatus)));
    }
}
