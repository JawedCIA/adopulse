namespace AdoPulse.AzureDevOps.Http;

/// <summary>
/// Reads each response body into memory up to the cap and refuses anything larger, whether the
/// size was announced in Content-Length or only discovered while reading.
/// </summary>
public sealed class ResponseLimitHandler(long maxBytes, HttpMessageHandler inner) : DelegatingHandler(inner)
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var response = await base.SendAsync(request, cancellationToken);
        if (response.Content.Headers.ContentLength > maxBytes)
        {
            response.Dispose();
            throw TooLarge();
        }

        var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var body = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken)) > 0)
        {
            if (body.Length + read > maxBytes)
            {
                response.Dispose();
                throw TooLarge();
            }
            body.Write(buffer, 0, read);
        }

        var buffered = new ByteArrayContent(body.ToArray());
        foreach (var header in response.Content.Headers)
        {
            buffered.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }
        response.Content.Dispose();
        response.Content = buffered;
        return response;
    }

    private AdoException TooLarge() =>
        new(AdoErrorKind.ResponseTooLarge, $"Azure DevOps sent a response larger than the {maxBytes / (1024 * 1024)} MB limit.");
}
