using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using AdoPulse.AzureDevOps;
using AdoPulse.Collector.Jobs;
using AdoPulse.Collector.Tests.Support;
using AdoPulse.Data;
using AdoPulse.MockAdo;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AdoPulse.Collector.Tests;

/// <summary>F-041 criterion 1: the attachments job; F-045 criterion 1: inspecting what was attached.</summary>
public sealed partial class AttachmentsJobTests
{
    private const string Pat = "example-pat-for-attachment-tests";

    private sealed record File(string Key, string Name, long Size, DateTimeOffset Attached);

    private sealed record Item(int Id, string Type, string Title, DateTimeOffset Changed, File[] Files);

    /// <summary>
    /// One project "Platform": work item types (a test case type with a custom name), WIQL for items with attachments
    /// changed since a time after an id, and work items with their relations. Records the WIQL queries.
    /// </summary>
    private sealed partial class Server
    {
        public List<Item> Items { get; } = [];

        /// <summary>The collection's projects; every project's WIQL answers from <see cref="Items"/>.</summary>
        public List<string> Projects { get; } = ["Platform"];

        public List<string> Queries { get; } = [];

        /// <summary>Attachment content by key (F-045); a key not listed is read as a short text file.</summary>
        public Dictionary<string, byte[]> Contents { get; } = [];

        /// <summary>Attachment keys answered with this status instead of content.</summary>
        public Dictionary<string, HttpStatusCode> Failing { get; } = [];

        public List<string> ContentReads { get; } = [];

        [GeneratedRegex(@"\[System\.ChangedDate\] >= '([^']+)'")]
        private static partial Regex ChangedSince();

        [GeneratedRegex(@"\[System\.Id\] > (\d+)")]
        private static partial Regex IdAfter();

        public FakeAdo Handler() => new((request, _) =>
        {
            var uri = request.RequestUri!;
            var path = Uri.UnescapeDataString(uri.AbsolutePath);
            var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
            if (path.EndsWith("/_apis/projects", StringComparison.Ordinal))
            {
                var projects = Projects.Select((name, index) => $"{{\"id\":\"{new Guid(index + 1, 0, 0, new byte[8])}\",\"name\":\"{name}\"}}");
                return Task.FromResult(FakeAdo.Json($"{{\"count\":{Projects.Count},\"value\":[{string.Join(',', projects)}]}}"));
            }
            if (path.EndsWith("/_apis/wit/workitemtypes", StringComparison.Ordinal))
            {
                return Task.FromResult(FakeAdo.Json(
                    "{\"count\":2,\"value\":[{\"name\":\"Testfall\",\"referenceName\":\"Microsoft.VSTS.WorkItemTypes.TestCase\"}," +
                    "{\"name\":\"Bug\",\"referenceName\":\"Microsoft.VSTS.WorkItemTypes.Bug\"}]}"));
            }
            if (path.EndsWith("/_apis/wit/wiql", StringComparison.Ordinal))
            {
                var text = JsonDocument.Parse(request.Content!.ReadAsStringAsync(CancellationToken.None).Result).RootElement.GetProperty("query").GetString()!;
                Assert.Contains("[System.AttachedFileCount] > 0", text, StringComparison.Ordinal);
                Assert.Equal("true", query["timePrecision"]);
                lock (Queries)
                {
                    Queries.Add(text);
                }
                var since = DateTimeOffset.Parse(ChangedSince().Match(text).Groups[1].Value, CultureInfo.InvariantCulture);
                var after = int.Parse(IdAfter().Match(text).Groups[1].Value, CultureInfo.InvariantCulture);
                var top = int.Parse(query["$top"]!, CultureInfo.InvariantCulture);
                var ids = Items.Where(item => item.Files.Length > 0 && item.Changed >= since && item.Id > after).Select(item => item.Id).Order().Take(top);
                return Task.FromResult(FakeAdo.Json($"{{\"workItems\":[{string.Join(',', ids.Select(id => $"{{\"id\":{id}}}"))}]}}"));
            }
            if (path.EndsWith("/_apis/wit/workitems", StringComparison.Ordinal))
            {
                Assert.Equal("relations", query["$expand"]);
                var ids = query["ids"]!.Split(',').Select(id => int.Parse(id, CultureInfo.InvariantCulture)).ToHashSet();
                var found = Items.Where(item => ids.Contains(item.Id)).Select(item =>
                    $"{{\"id\":{item.Id},\"fields\":{{\"System.TeamProject\":\"Platform\",\"System.WorkItemType\":\"{item.Type}\",\"System.Title\":\"{item.Title}\"}}," +
                    $"\"relations\":[{string.Join(',', item.Files.Select(file =>
                        $"{{\"rel\":\"AttachedFile\",\"url\":\"https://x/DefaultCollection/_apis/wit/attachments/{file.Key}\",\"attributes\":" +
                        $"{{\"authorizedDate\":\"{file.Attached:O}\",\"resourceSize\":{file.Size},\"name\":\"{file.Name}\"}}}}")
                        .Append("{\"rel\":\"System.LinkTypes.Hierarchy-Reverse\",\"url\":\"https://x/_apis/wit/workItems/1\"}")
                        // A link that is not an attachment, though shaped like one, is not stored.
                        .Append($"{{\"rel\":\"ArtifactLink\",\"url\":\"https://x/DefaultCollection/_apis/wit/attachments/{Guid.NewGuid()}\",\"attributes\":{{\"authorizedDate\":\"{item.Changed:O}\",\"resourceSize\":5,\"name\":\"link\"}}}}"))}]}}");
                return Task.FromResult(FakeAdo.Json($"{{\"count\":{ids.Count},\"value\":[{string.Join(',', found)}]}}"));
            }
            if (path.Contains("/_apis/wit/attachments/", StringComparison.Ordinal))
            {
                var key = path[(path.LastIndexOf('/') + 1)..];
                lock (ContentReads)
                {
                    ContentReads.Add(key);
                }
                if (Failing.TryGetValue(key, out var status))
                {
                    return Task.FromResult(FakeAdo.Json("{\"message\":\"failed\"}", status));
                }
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(Contents.TryGetValue(key, out var bytes) ? bytes : "plain text\n"u8.ToArray()),
                });
            }
            return Task.FromResult(FakeAdo.Json("{\"message\":\"no route\"}", HttpStatusCode.NotFound));
        });
    }

    private static Task<CollectorHarness> StartAsync(Dictionary<string, string?>? settings = null) =>
        CollectorHarness.StartAsync(settings ?? [], services =>
        {
            CollectorHarness.OnlyJobs()(services);
            services.AddSingleton<ICollectorJob, AttachmentsJob>();
        });

    private static async Task<List<AttachmentRecord>> StoredAsync(CollectorHarness harness)
    {
        await using var scope = harness.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>().AttachmentRecords.AsNoTracking()
            .OrderBy(attachment => attachment.AttachmentKey).ToListAsync(TestContext.Current.CancellationToken);
    }

    private static string Key(int n) => $"00000000-0000-0000-0000-{n:000000000000}";

    [Fact]
    public async Task The_first_run_stores_the_last_30_days_of_attachments_with_test_cases_found_by_reference_name()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Files");
        var now = harness.Clock.GetUtcNow();
        var server = new Server();
        server.Items.Add(new Item(1, "Testfall", "Login works", now.AddDays(-2),
            [new File(Key(1), "results.trx", 2048, now.AddDays(-2)), new File(Key(2), "old.png", 10, now.AddDays(-40))]));
        server.Items.Add(new Item(2, "Bug", new string('t', 300), now.AddDays(-5), [new File(Key(3), new string('f', 300), 99, now.AddDays(-5))]));
        server.Items.Add(new Item(3, "Bug", "Old", now.AddDays(-45), [new File(Key(4), "ancient.log", 5, now.AddDays(-45))]));
        harness.Clients.Serve("Files", server.Handler);

        await harness.TickAsync();

        Assert.Equal(CollectorRun.Succeeded, Assert.Single(await harness.RunsAsync()).Outcome);
        Assert.Contains(server.Queries, text => text.Contains($"[System.ChangedDate] >= '{now.AddDays(-30).UtcDateTime:yyyy-MM-dd'T'HH:mm:ss.fff'Z'}'", StringComparison.Ordinal));
        var stored = await StoredAsync(harness);
        Assert.Equal([Key(1), Key(3)], stored.Select(attachment => attachment.AttachmentKey));
        Assert.Equal((1, "Platform", "Testfall", true, "Login works", "results.trx", 2048L, now.AddDays(-2)),
            (stored[0].WorkItemId, stored[0].Project, stored[0].Type, stored[0].IsTestCase, stored[0].Title, stored[0].FileName, stored[0].Size, stored[0].AttachedDate));
        Assert.Equal((false, 200, 200), (stored[1].IsTestCase, stored[1].Title.Length, stored[1].FileName.Length));
    }

    [Fact]
    public async Task Later_runs_read_items_changed_since_the_last_one_and_store_each_attachment_once()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Again");
        var now = harness.Clock.GetUtcNow();
        var server = new Server();
        server.Items.Add(new Item(1, "Bug", "One", now.AddDays(-1), [new File(Key(1), "a.png", 1, now.AddDays(-1))]));
        harness.Clients.Serve("Again", server.Handler);
        await harness.TickAsync();
        server.Queries.Clear();

        harness.Clock.Advance(TimeSpan.FromMinutes(15));
        server.Items[0] = server.Items[0] with { Changed = harness.Clock.GetUtcNow(), Files = [.. server.Items[0].Files, new File(Key(2), "b.png", 2, harness.Clock.GetUtcNow())] };
        await harness.TickAsync();

        Assert.Contains($"[System.ChangedDate] >= '{now.AddMinutes(-2).UtcDateTime:yyyy-MM-dd'T'HH:mm:ss.fff'Z'}'", Assert.Single(server.Queries), StringComparison.Ordinal);
        Assert.Equal([Key(1), Key(2)], (await StoredAsync(harness)).Select(attachment => attachment.AttachmentKey));
    }

    [Fact]
    public async Task A_read_bigger_than_the_cap_continues_from_where_it_stopped()
    {
        await using var harness = await StartAsync(new Dictionary<string, string?> { ["Collector:Jobs:Attachments:MaxWorkItemsPerRun"] = "200" });
        await harness.AddProfileAsync("Many");
        var now = harness.Clock.GetUtcNow();
        var server = new Server();
        for (var id = 1; id <= 450; id++)
        {
            server.Items.Add(new Item(id, "Bug", "Item", now.AddDays(-1), [new File(Key(id), "a.png", 1, now.AddDays(-1))]));
        }
        harness.Clients.Serve("Many", server.Handler);

        await harness.TickAsync();
        Assert.Equal(200, (await StoredAsync(harness)).Count);
        server.Queries.Clear();
        harness.Clock.Advance(TimeSpan.FromMinutes(15));
        await harness.TickAsync();

        Assert.Contains("[System.Id] > 200", server.Queries[0], StringComparison.Ordinal);
        Assert.Equal(400, (await StoredAsync(harness)).Count);
        harness.Clock.Advance(TimeSpan.FromMinutes(15));
        await harness.TickAsync();
        Assert.Equal(450, (await StoredAsync(harness)).Count);
    }

    [Fact]
    public async Task A_run_stops_reading_in_time_and_succeeds()
    {
        await using var harness = await StartAsync(new Dictionary<string, string?> { ["Collector:RunTimeoutSeconds"] = "6" });
        await harness.AddProfileAsync("Slow");
        var now = harness.Clock.GetUtcNow();
        var server = new Server();
        for (var id = 1; id <= 1000; id++)
        {
            server.Items.Add(new Item(id, "Bug", "Item", now.AddDays(-1), [new File(Key(id), "a.png", 1, now.AddDays(-1))]));
        }
        var handler = server.Handler();
        // Each read of 200 work items takes 2 seconds of the job's time (played by the clock): reads stop at 4.5.
        harness.Clients.Serve("Slow", () => new FakeAdo(async (request, token) =>
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/_apis/wit/workitems", StringComparison.Ordinal))
            {
                harness.Clock.Elapse(TimeSpan.FromSeconds(2));
            }
            return await new HttpMessageInvoker(handler, disposeHandler: false).SendAsync(request, token);
        }));

        await harness.TickAsync();

        Assert.Equal(CollectorRun.Succeeded, Assert.Single(await harness.RunsAsync()).Outcome);
        Assert.InRange((await StoredAsync(harness)).Count, 200, 600);
    }

    /// <summary>A server whose WIQL for each project takes 2 seconds of the job's time (played by the clock); records the projects read.</summary>
    private static Func<HttpMessageHandler> SlowWiql(CollectorHarness harness, Server server, List<string> projectsRead)
    {
        var handler = server.Handler();
        return () => new FakeAdo(async (request, token) =>
        {
            var path = Uri.UnescapeDataString(request.RequestUri!.AbsolutePath);
            if (path.EndsWith("/_apis/wit/wiql", StringComparison.Ordinal))
            {
                projectsRead.Add(path.Split('/')[^4]);
                harness.Clock.Elapse(TimeSpan.FromSeconds(2));
            }
            return await new HttpMessageInvoker(handler, disposeHandler: false).SendAsync(request, token);
        });
    }

    [Fact]
    public async Task Inspection_gets_its_share_of_the_run_even_when_reading_projects_would_use_it_all()
    {
        // Reading stops starting projects at half the run time (3 s of 6), so inspection still has until 4.5 s.
        await using var harness = await StartAsync(new Dictionary<string, string?> { ["Collector:RunTimeoutSeconds"] = "6" });
        await harness.AddProfileAsync("ManyProjects");
        var now = harness.Clock.GetUtcNow();
        var server = new Server();
        server.Projects.AddRange(["P2", "P3", "P4", "P5"]);
        server.Items.Add(new Item(1, "Bug", "Files", now.AddMinutes(-1),
            [.. Enumerable.Range(1, 5).Select(n => new File(Key(n), "a.txt", 8, now.AddHours(-10 + n)))]));
        var read = new List<string>();
        harness.Clients.Serve("ManyProjects", SlowWiql(harness, server, read));

        await harness.TickAsync();

        Assert.Equal(CollectorRun.Succeeded, Assert.Single(await harness.RunsAsync()).Outcome);
        Assert.Equal(2, read.Count);
        Assert.All(await StoredAsync(harness), attachment => Assert.Equal("text", attachment.RealType));
    }

    [Fact]
    public async Task Each_run_starts_with_the_projects_read_least_recently_so_every_project_is_reached()
    {
        await using var harness = await StartAsync(new Dictionary<string, string?> { ["Collector:RunTimeoutSeconds"] = "6" });
        await harness.AddProfileAsync("Rotating");
        var server = new Server();
        server.Projects.AddRange(["P2", "P3", "P4", "P5"]);
        var read = new List<string>();
        harness.Clients.Serve("Rotating", SlowWiql(harness, server, read));

        for (var run = 0; run < 3; run++)
        {
            await harness.TickAsync();
            harness.Clock.Advance(TimeSpan.FromMinutes(15));
        }

        // Two projects fit in a run: Platform and P2, then P3 and P4, then P5 and the least recently read again.
        Assert.Equal(["Platform", "P2", "P3", "P4", "P5", "Platform"], read);
    }

    private static readonly byte[] _windowsExecutable = [0x4D, 0x5A, 0x90, 0x00, 0x03, 0x00, 0x00, 0x00];
    private static readonly byte[] _png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    [Fact]
    public async Task Each_new_attachment_is_inspected_once_for_its_real_type_and_whether_its_name_fits()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Types");
        var now = harness.Clock.GetUtcNow();
        var server = new Server();
        var longName = new string('n', 300) + ".txt";
        server.Items.Add(new Item(1, "Bug", "Files", now.AddDays(-1), [
            new File(Key(1), "repro-steps.txt", 8, now.AddDays(-1)),
            new File(Key(2), "screenshot.png", 8, now.AddDays(-1)),
            new File(Key(3), "build.log", 8, now.AddDays(-1)),
            new File(Key(4), longName, 8, now.AddDays(-1))]));
        server.Contents[Key(1)] = _windowsExecutable;
        server.Contents[Key(2)] = _png;
        server.Contents[Key(4)] = _windowsExecutable;
        harness.Clients.Serve("Types", server.Handler);

        await harness.TickAsync();

        var stored = await StoredAsync(harness);
        Assert.Equal(
            [("windowsExecutable", true), ("png", false), ("text", false), ("windowsExecutable", true)],
            stored.Select(attachment => (attachment.RealType, attachment.NameMismatch)));
        // A name cut to fit keeps its extension, so a long name cannot hide it.
        Assert.Equal((200, true), (stored[3].FileName.Length, stored[3].FileName.EndsWith(".txt", StringComparison.Ordinal)));
        Assert.Equal(4, server.ContentReads.Count);

        harness.Clock.Advance(TimeSpan.FromMinutes(15));
        await harness.TickAsync();
        Assert.Equal(4, server.ContentReads.Count);
    }

    [Fact]
    public async Task With_inspection_turned_off_no_content_is_read()
    {
        await using var harness = await StartAsync(new Dictionary<string, string?> { ["Collector:Jobs:Attachments:InspectContent"] = "false" });
        await harness.AddProfileAsync("Off");
        var now = harness.Clock.GetUtcNow();
        var server = new Server();
        server.Items.Add(new Item(1, "Bug", "Files", now.AddDays(-1), [new File(Key(1), "repro-steps.txt", 8, now.AddDays(-1))]));
        server.Contents[Key(1)] = _windowsExecutable;
        harness.Clients.Serve("Off", server.Handler);

        await harness.TickAsync();

        Assert.Empty(server.ContentReads);
        var stored = Assert.Single(await StoredAsync(harness));
        Assert.Equal(((string?)null, false), (stored.RealType, stored.NameMismatch));
    }

    [Fact]
    public async Task A_failed_read_leaves_the_type_unknown_and_three_in_a_row_leave_the_rest_for_the_next_run()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Failing");
        var now = harness.Clock.GetUtcNow();
        var server = new Server();
        // Newest first: file 6 fails, 5 reads (the count starts again), 4, 3, 2 fail in a row, so 1 waits.
        server.Items.Add(new Item(1, "Bug", "Files", now.AddMinutes(-1),
            [.. Enumerable.Range(1, 6).Select(n => new File(Key(n), "a.png", 8, now.AddHours(-10 + n)))]));
        foreach (var n in new[] { 2, 3, 4, 6 })
        {
            server.Failing[Key(n)] = HttpStatusCode.NotFound;
        }
        server.Contents[Key(5)] = _png;
        harness.Clients.Serve("Failing", server.Handler);

        await harness.TickAsync();

        Assert.Equal(CollectorRun.Succeeded, Assert.Single(await harness.RunsAsync()).Outcome);
        Assert.Equal([null, "unknown", "unknown", "unknown", "png", "unknown"], (await StoredAsync(harness)).Select(attachment => attachment.RealType));
        Assert.All((await StoredAsync(harness)).Where(attachment => attachment.RealType == "unknown"), attachment => Assert.False(attachment.NameMismatch));

        harness.Clock.Advance(TimeSpan.FromMinutes(15));
        await harness.TickAsync();
        Assert.Equal(["text", "unknown", "unknown", "unknown", "png", "unknown"], (await StoredAsync(harness)).Select(attachment => attachment.RealType));
    }

    [Fact]
    public async Task Inspections_are_capped_per_run_newest_first()
    {
        await using var harness = await StartAsync(new Dictionary<string, string?> { ["Collector:Jobs:Attachments:MaxInspectionsPerRun"] = "10" });
        await harness.AddProfileAsync("Capped");
        var now = harness.Clock.GetUtcNow();
        var server = new Server();
        server.Items.Add(new Item(1, "Bug", "Files", now.AddMinutes(-1),
            [.. Enumerable.Range(1, 25).Select(n => new File(Key(n), "a.txt", 8, now.AddHours(-30 + n)))]));
        harness.Clients.Serve("Capped", server.Handler);

        await harness.TickAsync();

        var stored = await StoredAsync(harness);
        Assert.Equal(Enumerable.Range(16, 10).Select(Key), stored.Where(attachment => attachment.RealType is not null).Select(attachment => attachment.AttachmentKey));
        harness.Clock.Advance(TimeSpan.FromMinutes(15));
        await harness.TickAsync();
        Assert.Equal(20, (await StoredAsync(harness)).Count(attachment => attachment.RealType is not null));
    }

    [Fact]
    public async Task Inspection_stops_in_time_and_the_run_succeeds()
    {
        await using var harness = await StartAsync(new Dictionary<string, string?> { ["Collector:RunTimeoutSeconds"] = "6" });
        await harness.AddProfileAsync("SlowRead");
        var now = harness.Clock.GetUtcNow();
        var server = new Server();
        server.Items.Add(new Item(1, "Bug", "Files", now.AddMinutes(-1),
            [.. Enumerable.Range(1, 20).Select(n => new File(Key(n), "a.txt", 8, now.AddHours(-30 + n)))]));
        var handler = server.Handler();
        // Each content read takes 1.5 seconds of the job's time (played by the clock): reads start at 0, 1.5, and 3 and
        // stop at 4.5, inside the 6-second limit.
        harness.Clients.Serve("SlowRead", () => new FakeAdo(async (request, token) =>
        {
            if (request.RequestUri!.AbsolutePath.Contains("/_apis/wit/attachments/", StringComparison.Ordinal))
            {
                harness.Clock.Elapse(TimeSpan.FromSeconds(1.5));
            }
            return await new HttpMessageInvoker(handler, disposeHandler: false).SendAsync(request, token);
        }));

        await harness.TickAsync();

        Assert.Equal(CollectorRun.Succeeded, Assert.Single(await harness.RunsAsync()).Outcome);
        Assert.Equal(3, server.ContentReads.Count);
        Assert.Equal(20, (await StoredAsync(harness)).Count);
    }

    [Theory]
    [InlineData("notPermitted")]
    [InlineData("notAvailable")]
    public async Task A_profile_without_work_items_is_skipped(string status)
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("NoWit", null, new ProbeArea { Area = "workItems", Status = status });

        await harness.TickAsync();

        var run = Assert.Single(await harness.RunsAsync());
        Assert.Equal(CollectorRun.Skipped, run.Outcome);
        Assert.Contains("Work items are not", run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Is_registered_every_15_minutes_by_default_with_its_own_settings()
    {
        await using var harness = await CollectorHarness.StartAsync(new Dictionary<string, string?>
        {
            ["Collector:Jobs:Attachments:IntervalSeconds"] = "600",
        });

        var job = harness.Services.GetServices<ICollectorJob>().Single(candidate => candidate.Name == "attachments");
        var defaults = new CollectorOptions().Jobs.Attachments;

        Assert.Equal((true, 900, 2000), (defaults.Enabled, defaults.IntervalSeconds, defaults.MaxWorkItemsPerRun));
        Assert.Equal((true, 500), (defaults.InspectContent, defaults.MaxInspectionsPerRun));
        Assert.Equal(600, job.Settings.IntervalSeconds);
        var options = new CollectorOptions();
        options.Jobs.Attachments.MaxWorkItemsPerRun = 199;
        options.Jobs.Attachments.MaxInspectionsPerRun = 9;
        var failure = new CollectorOptionsValidator().Validate(null, options).FailureMessage;
        Assert.Contains("Collector:Jobs:Attachments:MaxWorkItemsPerRun", failure, StringComparison.Ordinal);
        Assert.Contains("Collector:Jobs:Attachments:MaxInspectionsPerRun must be at least 10", failure, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reads_the_mocks_recent_attachments()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Production",
            ApplicationName = typeof(MockHost).Assembly.GetName().Name,
            ContentRootPath = AppContext.BaseDirectory,
        });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["MockAdo:Pat"] = Pat,
            ["MockAdo:AdminKey"] = "example-admin-key-for-attachment-tests",
            ["MockAdo:Scenario"] = "default",
        });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        MockHost.ConfigureServices(builder);
        await using var mock = builder.Build();
        MockHost.ConfigurePipeline(mock);
        await mock.StartAsync(TestContext.Current.CancellationToken);
        var url = new Uri(mock.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single() + "/");

        await using var harness = await StartAsync();
        harness.Clock.Advance(DateTimeOffset.UtcNow - harness.Clock.GetUtcNow());
        await harness.AddProfileAsync("Mock");
        harness.Clients.Serve("Mock", _ => AdoClient.Create(new AdoConnection { BaseUrl = url, AuthMode = AdoAuthMode.Pat, Secret = Pat }));

        await harness.TickAsync();

        Assert.Equal(CollectorRun.Succeeded, Assert.Single(await harness.RunsAsync()).Outcome);
        var stored = await StoredAsync(harness);
        Assert.NotEmpty(stored);
        Assert.All(stored, attachment =>
        {
            Assert.True(attachment.AttachedDate >= harness.Clock.GetUtcNow().AddDays(-30));
            Assert.True(attachment.Size > 0);
            Assert.False(string.IsNullOrEmpty(attachment.FileName));
            Assert.Equal(attachment.Type == "Test Case", attachment.IsTestCase);
            // F-045: the mock's content is inspected; it never makes up a type this check cannot tell.
            Assert.NotNull(attachment.RealType);
            Assert.NotEqual("unknown", attachment.RealType);
            Assert.Equal(AdoPulse.Core.Files.FileSignature.Mismatch(attachment.FileName, attachment.RealType!) is not null, attachment.NameMismatch);
        });
        await mock.StopAsync(TestContext.Current.CancellationToken);
    }
}
