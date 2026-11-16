using System.Net;
using System.Net.Http.Headers;
using AdoPulse.AzureDevOps.Tests.Support;

namespace AdoPulse.AzureDevOps.Tests;

/// <summary>Criterion 3: the host allowlist, timeouts, and the response size cap.</summary>
public sealed class LimitsTests
{
    private static readonly Uri _base = new("https://ado.example.local:8443/tfs/");

    private static AdoConnection Connection() => new() { BaseUrl = _base, AuthMode = AdoAuthMode.Pat, Secret = "example-pat" };

    [Theory]
    [InlineData("https://elsewhere.example.local:8443/tfs/DefaultCollection/_apis/projects")]
    [InlineData("https://ado.example.local:9443/tfs/DefaultCollection/_apis/projects")]
    [InlineData("http://ado.example.local:8443/tfs/DefaultCollection/_apis/projects")]
    public async Task Requests_to_any_other_scheme_host_or_port_are_refused_before_sending(string url)
    {
        var fake = new FakeAdo(() => FakeAdo.Projects(1));
        using var client = AdoClient.Create(Connection(), transport: fake);

        var error = await Assert.ThrowsAsync<AdoException>(() => client.GetAsync<System.Text.Json.JsonElement>(url, TestContext.Current.CancellationToken));

        Assert.Equal(AdoErrorKind.HostNotAllowed, error.Kind);
        Assert.Empty(fake.Requests);
    }

    [Fact]
    public async Task The_host_check_ignores_case()
    {
        var fake = new FakeAdo(() => FakeAdo.Projects(1));
        using var client = AdoClient.Create(Connection(), transport: fake);

        await client.GetAsync<System.Text.Json.JsonElement>("https://ADO.Example.Local:8443/tfs/DefaultCollection/_apis/projects", TestContext.Current.CancellationToken);

        Assert.Single(fake.Requests);
    }

    [Fact]
    public async Task Every_request_carries_the_api_version()
    {
        var fake = new FakeAdo(() => FakeAdo.Json("{\"count\":0,\"value\":[]}"));
        using var client = AdoClient.Create(Connection(), transport: fake);

        await client.GetPoolsAsync("DefaultCollection", TestContext.Current.CancellationToken);

        Assert.Equal("https://ado.example.local:8443/tfs/DefaultCollection/_apis/distributedtask/pools?api-version=7.0",
            Assert.Single(fake.Requests).RequestUri!.ToString());
    }

    [Fact]
    public async Task A_request_that_takes_too_long_times_out()
    {
        var fake = new FakeAdo(async (_, _, requestAborted) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(30), requestAborted);
            return FakeAdo.Projects(1);
        });
        var delays = new RecordedDelays();
        using var client = AdoClient.Create(Connection(), new AdoClientOptions { Timeout = TimeSpan.FromMilliseconds(100) },
            transport: fake, hooks: new AdoClientHooks { Delay = delays.Delay });

        var error = await Assert.ThrowsAsync<AdoException>(() => client.GetPoolsAsync("DefaultCollection", TestContext.Current.CancellationToken));

        Assert.Equal(AdoErrorKind.Timeout, error.Kind);
        Assert.Equal(3, fake.Requests.Count);
    }

    [Fact]
    public async Task A_response_announced_as_too_large_is_refused_without_reading_it()
    {
        var fake = new FakeAdo(() =>
        {
            var response = FakeAdo.Projects(1);
            response.Content.Headers.ContentLength = 17L * 1024 * 1024;
            return response;
        });
        using var client = AdoClient.Create(Connection(), transport: fake);

        var error = await Assert.ThrowsAsync<AdoException>(() => client.GetPoolsAsync("DefaultCollection", TestContext.Current.CancellationToken));

        Assert.Equal(AdoErrorKind.ResponseTooLarge, error.Kind);
    }

    [Fact]
    public async Task A_response_that_grows_past_the_cap_while_streaming_is_refused()
    {
        // No Content-Length: the body's size is only found out while reading it.
        var fake = new FakeAdo(() => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(new UnknownLengthStream(new byte[2048])) { Headers = { ContentType = new MediaTypeHeaderValue("application/json") } },
        });
        using var client = AdoClient.Create(Connection(), new AdoClientOptions { MaxResponseBytes = 1024 }, transport: fake);

        var error = await Assert.ThrowsAsync<AdoException>(() => client.GetPoolsAsync("DefaultCollection", TestContext.Current.CancellationToken));

        Assert.Single(fake.Requests);
        Assert.Equal(AdoErrorKind.ResponseTooLarge, error.Kind);
    }

    /// <summary>A readable stream that cannot seek, so HTTP cannot know its length up front.</summary>
    private sealed class UnknownLengthStream(byte[] data) : Stream
    {
        private readonly MemoryStream _inner = new(data);

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _inner.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
