using System.Net;
using System.Text;

namespace AdoPulse.AzureDevOps.Tests.Support;

/// <summary>
/// A scripted Azure DevOps stand-in: each request is answered by the next script step (the last one
/// repeats), and every request is recorded. Used where a real server cannot easily misbehave on cue.
/// </summary>
public sealed class FakeAdo : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, int, CancellationToken, Task<HttpResponseMessage>> _respond;

    public FakeAdo(Func<HttpRequestMessage, int, CancellationToken, Task<HttpResponseMessage>> respond)
    {
        _respond = respond;
    }

    public FakeAdo(Func<HttpRequestMessage, int, Task<HttpResponseMessage>> respond)
        : this((request, attempt, _) => respond(request, attempt))
    {
    }

    public FakeAdo(params Func<HttpResponseMessage>[] steps)
        : this((_, attempt) => Task.FromResult(steps[Math.Min(attempt, steps.Length - 1)]()))
    {
    }

    public List<HttpRequestMessage> Requests { get; } = [];

    public List<string?> AuthorizationHeaders { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        int attempt;
        lock (Requests)
        {
            attempt = Requests.Count;
            Requests.Add(request);
            AuthorizationHeaders.Add(request.Headers.Authorization?.ToString());
        }
        var response = await _respond(request, attempt, cancellationToken);
        response.RequestMessage ??= request;
        return response;
    }

    public static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK, string? continuationToken = null)
    {
        var response = new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        if (continuationToken is not null)
        {
            response.Headers.Add("x-ms-continuationtoken", continuationToken);
        }
        return response;
    }

    public static HttpResponseMessage Status(HttpStatusCode status, TimeSpan? retryAfter = null)
    {
        var response = new HttpResponseMessage(status) { Content = new StringContent("{\"message\":\"failure\"}", Encoding.UTF8, "application/json") };
        if (retryAfter is { } wait)
        {
            response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(wait);
        }
        return response;
    }

    public static HttpResponseMessage Projects(int count) =>
        Json($"{{\"count\":{count},\"value\":[{string.Join(',', Enumerable.Range(0, count).Select(i => $"{{\"id\":\"{Guid.NewGuid()}\",\"name\":\"p{i}\"}}"))}]}}");
}
