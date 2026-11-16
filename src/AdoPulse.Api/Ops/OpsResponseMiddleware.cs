using System.IO.Compression;
using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace AdoPulse.Api.Ops;

/// <summary>Section ResponseCompression: compression of the Ops read endpoints.</summary>
public sealed class ResponseCompressionSettings
{
    public const string SectionName = "ResponseCompression";

    public bool Enabled { get; set; } = true;

    /// <summary>Smaller bodies are sent as they are: compressing them saves nothing.</summary>
    public int MinimumBytes { get; set; } = 1024;
}

/// <summary>
/// ETags and compression for /api/ops only (F-024). It runs after authorization, so a request that is
/// not allowed never gets a 304. A successful JSON body gets a weak ETag from its hash and
/// <c>Cache-Control: private, no-cache</c> (browsers revalidate, shared caches keep out); a matching
/// If-None-Match gets 304 with no body. Bodies of at least <see cref="ResponseCompressionSettings.MinimumBytes"/>
/// are compressed with Brotli or gzip. Compression is limited to these read endpoints on purpose: their
/// bodies carry no secrets and reflect no user input, so the BREACH class of attacks has nothing to recover.
/// </summary>
public sealed class OpsResponseMiddleware(RequestDelegate next, IOptions<ResponseCompressionSettings> settings)
{
    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var response = context.Response;
        var original = response.Body;
        await using var buffer = new MemoryStream();
        response.Body = buffer;
        try
        {
            await next(context);
        }
        finally
        {
            response.Body = original;
        }

        var body = buffer.ToArray();
        if (response.StatusCode != StatusCodes.Status200OK || response.ContentType?.StartsWith("application/json", StringComparison.Ordinal) != true)
        {
            await original.WriteAsync(body, context.RequestAborted);
            return;
        }

        var etag = new EntityTagHeaderValue($"\"{Convert.ToBase64String(SHA256.HashData(body)[..16]).TrimEnd('=')}\"", isWeak: true);
        response.Headers.ETag = etag.ToString();
        response.Headers.CacheControl = "private, no-cache";
        response.Headers.Vary = HeaderNames.AcceptEncoding;
        if (Matches(context.Request.Headers.IfNoneMatch, etag))
        {
            response.StatusCode = StatusCodes.Status304NotModified;
            response.ContentLength = 0;
            return;
        }

        var encoding = settings.Value.Enabled && body.Length >= settings.Value.MinimumBytes
            ? ChooseEncoding(context.Request.Headers.AcceptEncoding)
            : null;
        if (encoding is not null)
        {
            body = Compress(body, encoding);
            response.Headers.ContentEncoding = encoding;
        }
        response.ContentLength = body.Length;
        await original.WriteAsync(body, context.RequestAborted);
    }

    private static bool Matches(Microsoft.Extensions.Primitives.StringValues ifNoneMatch, EntityTagHeaderValue etag) =>
        EntityTagHeaderValue.TryParseList(ifNoneMatch, out var candidates)
        && candidates.Any(candidate => candidate.Equals(EntityTagHeaderValue.Any) || candidate.Compare(etag, useStrongComparison: false));

    /// <summary>Brotli when the client takes it, otherwise gzip, otherwise none.</summary>
    private static string? ChooseEncoding(Microsoft.Extensions.Primitives.StringValues acceptEncoding)
    {
        if (!StringWithQualityHeaderValue.TryParseList(acceptEncoding, out var accepted))
        {
            return null;
        }
        bool Takes(string name) => accepted.Any(value =>
            string.Equals(value.Value.Value, name, StringComparison.OrdinalIgnoreCase) && (value.Quality ?? 1) > 0);
        return Takes("br") ? "br" : Takes("gzip") ? "gzip" : null;
    }

    private static byte[] Compress(byte[] body, string encoding)
    {
        using var output = new MemoryStream();
        using (Stream compressor = encoding == "br"
            ? new BrotliStream(output, CompressionLevel.Fastest)
            : new GZipStream(output, CompressionLevel.Fastest))
        {
            compressor.Write(body);
        }
        return output.ToArray();
    }
}
