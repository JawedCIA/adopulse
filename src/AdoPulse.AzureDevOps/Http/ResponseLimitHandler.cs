namespace AdoPulse.AzureDevOps.Http;

/// <summary>
/// Reads each response body into memory up to the cap and refuses anything larger, whether the
/// size was announced in Content-Length or only discovered while reading. A request that sets
/// <see cref="ReadAtMost"/> (the first bytes of an attachment, F-045) gets only that many bytes of a
/// successful body, and the rest of the download is abandoned unread.
/// </summary>
public sealed class ResponseLimitHandler(long maxBytes, HttpMessageHandler inner) : DelegatingHandler(inner)
{
    /// <summary>Keep only the first bytes of a successful body and close the download after them.</summary>
    public static readonly HttpRequestOptionsKey<int> ReadAtMost = new("AdoPulse.ReadAtMost");

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var response = await base.SendAsync(request, cancellationToken);
        var prefix = response.IsSuccessStatusCode && request.Options.TryGetValue(ReadAtMost, out var wanted) && wanted > 0 && wanted <= maxBytes
            ? wanted
            : (int?)null;
        if (prefix is null && response.Content.Headers.ContentLength > maxBytes)
        {
            response.Dispose();
            throw TooLarge();
        }

        var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var body = new MemoryStream();
        var buffer = new byte[prefix is { } size ? Math.Min(size, 81920) : 81920];
        int read;
        while ((read = await stream.ReadAsync(buffer.AsMemory(0, prefix is { } limit ? (int)Math.Min(buffer.Length, limit - body.Length) : buffer.Length), cancellationToken)) > 0)
        {
            if (body.Length + read > maxBytes)
            {
                response.Dispose();
                throw TooLarge();
            }
            body.Write(buffer, 0, read);
            if (body.Length == prefix)
            {
                break;
            }
        }

        var buffered = new ByteArrayContent(body.ToArray());
        foreach (var header in response.Content.Headers)
        {
            // A cut-off body no longer has the announced length.
            if (prefix is null || !header.Key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
            {
                buffered.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }
        }
        response.Content.Dispose();
        response.Content = buffered;
        return response;
    }

    private AdoException TooLarge() =>
        new(AdoErrorKind.ResponseTooLarge, $"Azure DevOps sent a response larger than the {maxBytes / (1024 * 1024)} MB limit.");
}
