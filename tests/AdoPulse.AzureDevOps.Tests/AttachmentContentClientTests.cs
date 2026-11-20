using System.Net;
using AdoPulse.AzureDevOps.Tests.Support;

namespace AdoPulse.AzureDevOps.Tests;

/// <summary>F-045 criterion 1: the first bytes of an attachment, read and then cut off.</summary>
public sealed class AttachmentContentClientTests(MockAdoServer mock) : IClassFixture<MockAdoServer>
{
    private static readonly Uri _base = new("https://ado.example.local/tfs/");

    /// <summary>An endless body that counts how much of it was read.</summary>
    private sealed class EndlessStream : Stream
    {
        public long Served { get; private set; }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => Served; set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            Array.Fill(buffer, (byte)'a', offset, count);
            Served += count;
            return count;
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public async Task The_first_bytes_of_a_mock_attachment_are_read()
    {
        using var client = AdoClient.Create(mock.Connection());
        var project = (await client.GetProjectsAsync(MockAdoServer.Collection, 10, TestContext.Current.CancellationToken)
            .FirstAsync(TestContext.Current.CancellationToken)).Name!;
        var ids = await client.QueryWiqlAsync(MockAdoServer.Collection, project,
            "SELECT [System.Id] FROM WorkItems WHERE [System.TeamProject] = @project AND [System.AttachedFileCount] > 0 ORDER BY [System.Id]",
            20, false, TestContext.Current.CancellationToken);
        var item = (await client.GetWorkItemsWithRelationsAsync(MockAdoServer.Collection, ids, TestContext.Current.CancellationToken))[0];
        var url = item.Relations!.First(relation => relation.Rel == "AttachedFile").Url!;
        var id = Guid.Parse(url[(url.LastIndexOf('/') + 1)..]);

        var bytes = await client.ReadAttachmentStartAsync(MockAdoServer.Collection, id, 512, TestContext.Current.CancellationToken);

        Assert.InRange(bytes.Length, 16, 512);
    }

    [Fact]
    public async Task Reading_stops_after_the_bytes_asked_for_instead_of_downloading_the_file()
    {
        var body = new EndlessStream();
        // A 100 MB file, past the 16 MB cap on a response: only its start is read, so it is not refused.
        var content = new StreamContent(body);
        content.Headers.ContentLength = 100L * 1024 * 1024;
        var fake = new FakeAdo((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content }));
        byte[] bytes;
        using (var client = AdoClient.Create(new AdoConnection { BaseUrl = _base, AuthMode = AdoAuthMode.Pat, Secret = "x" }, transport: fake,
            hooks: new AdoClientHooks { Delay = (_, _) => Task.CompletedTask }))
        {
            bytes = await client.ReadAttachmentStartAsync("Default Collection", Guid.Parse("11111111-2222-3333-4444-555555555555"), 512, TestContext.Current.CancellationToken);
        }

        Assert.Equal(512, bytes.Length);
        Assert.True(body.Served < 1024 * 1024, $"read {body.Served} bytes");
        var uri = Assert.Single(fake.Requests).RequestUri!;
        Assert.Equal("/tfs/Default%20Collection/_apis/wit/attachments/11111111-2222-3333-4444-555555555555", uri.AbsolutePath);
        Assert.Contains("api-version=7.0", uri.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_missing_attachment_is_not_found()
    {
        var fake = new FakeAdo((_, _) => Task.FromResult(FakeAdo.Status(HttpStatusCode.NotFound)));
        using var client = AdoClient.Create(new AdoConnection { BaseUrl = _base, AuthMode = AdoAuthMode.Pat, Secret = "x" }, transport: fake,
            hooks: new AdoClientHooks { Delay = (_, _) => Task.CompletedTask });

        var error = await Assert.ThrowsAsync<AdoException>(() =>
            client.ReadAttachmentStartAsync("DefaultCollection", Guid.NewGuid(), 512, TestContext.Current.CancellationToken));

        Assert.Equal(AdoErrorKind.NotFound, error.Kind);
    }
}
