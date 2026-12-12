namespace AdoPulse.Api.Health;

/// <summary>
/// <c>AdoPulse.Api health [--port N]</c> (F-075): Docker's health check, for images with no shell or curl. Asks this
/// machine's readiness probe and exits 0 when it answers "Healthy", 1 otherwise. It only ever calls
/// http://127.0.0.1 on the app's own HTTP port (the first of ASPNETCORE_HTTP_PORTS, else 8080), never another host and
/// never through a proxy, so it cannot be used to make outbound calls.
/// </summary>
public static class HealthCommand
{
    public const string Name = "health";

    private const string Usage = "Usage: AdoPulse.Api health [--port <1-65535>]   (asks http://127.0.0.1:<port>/health/ready)";
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(5);

    public static async Task<int> RunAsync(
        string[] args, Func<string, string?> environment, TextWriter output, TextWriter errors, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(errors);

        int port;
        if (args.Length == 0)
        {
            port = PortFrom(environment);
        }
        else if (args is ["--port", var value] && int.TryParse(value, out var given) && given is >= 1 and <= 65535)
        {
            port = given;
        }
        else
        {
            await errors.WriteLineAsync(Usage);
            return 1;
        }

        var url = new Uri($"http://127.0.0.1:{port}{HealthEndpoints.ReadyPath}");
        using var handler = new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false };
        using var client = new HttpClient(handler) { Timeout = _timeout };
        try
        {
            using var response = await client.GetAsync(url, cancellationToken);
            var status = await response.Content.ReadAsStringAsync(cancellationToken);
            if (response.IsSuccessStatusCode && status == "Healthy")
            {
                await output.WriteLineAsync("Healthy");
                return 0;
            }
            await errors.WriteLineAsync($"AdoPulse is not ready ({(int)response.StatusCode} {Short(status)}).");
            return 1;
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            await errors.WriteLineAsync($"AdoPulse did not answer on port {port} ({error.GetType().Name}).");
            return 1;
        }
    }

    /// <summary>The first port of ASPNETCORE_HTTP_PORTS (as the .NET container images set it), else 8080.</summary>
    public static int PortFrom(Func<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        var first = environment("ASPNETCORE_HTTP_PORTS")?.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault();
        return int.TryParse(first, out var port) && port is >= 1 and <= 65535 ? port : 8080;
    }

    private static string Short(string text) => text.Length <= 40 ? text : text[..40];
}
