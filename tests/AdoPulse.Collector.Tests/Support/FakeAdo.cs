using System.Net;
using System.Text;

namespace AdoPulse.Collector.Tests.Support;

/// <summary>Answers each request with the given function; records the paths asked for.</summary>
public sealed class FakeAdo(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
{
    public List<string> Paths { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        lock (Paths)
        {
            Paths.Add(request.RequestUri!.AbsolutePath);
        }
        return respond(request, cancellationToken);
    }

    public static FakeAdo Always(HttpStatusCode status, string body = "{}") =>
        new((_, _) => Task.FromResult(Json(body, status)));

    /// <summary>One pool ("Linux", id 1) with <paramref name="agents"/> online agents, the first one busy.</summary>
    public static FakeAdo OnePool(int agents) => new((request, _) =>
    {
        var path = request.RequestUri!.AbsolutePath;
        if (path.EndsWith("/pools", StringComparison.Ordinal))
        {
            return Task.FromResult(Json("{\"count\":1,\"value\":[{\"id\":1,\"name\":\"Linux\"}]}"));
        }
        var items = Enumerable.Range(1, agents).Select(i =>
            $"{{\"id\":{i},\"name\":\"agent-{i}\",\"status\":\"online\",\"enabled\":true,\"version\":\"3.230.0\"" +
            (i == 1 ? ",\"assignedRequest\":{\"requestId\":77}" : "") + "}");
        return Task.FromResult(Json($"{{\"count\":{agents},\"value\":[{string.Join(',', items)}]}}"));
    });

    public static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK, string? continuationToken = null)
    {
        var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        if (continuationToken is not null)
        {
            response.Headers.Add("x-ms-continuationtoken", continuationToken);
        }
        return response;
    }
}
