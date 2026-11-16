using System.Net.Http.Headers;
using System.Text;

namespace AdoPulse.AzureDevOps.Http;

/// <summary>Adds a PAT as Basic with an empty username, as Azure DevOps expects. Runs after the host check.</summary>
public sealed class PatAuthHandler(string pat, HttpMessageHandler inner) : DelegatingHandler(inner)
{
    private readonly AuthenticationHeaderValue _header = new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(":" + pat)));

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        request.Headers.Authorization = _header;
        return base.SendAsync(request, cancellationToken);
    }
}
