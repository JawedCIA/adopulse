using System.Globalization;
using System.Net.Mail;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using AdoPulse.AzureDevOps;
using AdoPulse.AzureDevOps.Http;
using AdoPulse.Data;

namespace AdoPulse.Api.Alerting;

/// <summary>
/// Alert email (F-061) through the configured relay, with a small SMTP client of its own: .NET's SmtpClient has no
/// implicit TLS and trusts certificates only through a process-wide callback. TLS is always on, either from the start
/// (implicit, usually port 465) or by STARTTLS before anything else is sent; a server that does not offer STARTTLS is
/// refused. Certificates are validated as for connections, with the settings' internal CA bundle when there is one
/// (<see cref="TlsValidation"/>). Header values are stripped of line breaks, the subject and body are encoded, and errors
/// never carry the password or the server's replies, only their status codes.
/// </summary>
public sealed class EmailChannel(IAlertSecrets secrets) : IAlertChannel
{
    public const string ChannelName = "email";
    public const string StartTls = "startTls";
    public const string ImplicitTls = "implicit";

    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(30);

    public string Name => ChannelName;

    public bool IsConfigured(AlertSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return !string.IsNullOrWhiteSpace(settings.SmtpHost) && !string.IsNullOrWhiteSpace(settings.SmtpFrom)
            && settings.SmtpTls is StartTls or ImplicitTls && settings.SmtpPort is > 0 and <= 65535;
    }

    public bool IsOn(AlertRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return rule.Email && AlertEngine.Recipients(rule).Count > 0;
    }

    public async Task SendAsync(AlertMessage message, AlertSettings settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(settings);
        var host = settings.SmtpHost!;
        var recipients = message.Recipients.Where(IsAddress).ToList();
        if (recipients.Count == 0 || !IsAddress(settings.SmtpFrom!))
        {
            throw new AlertDeliveryException("The sender or recipient addresses are not valid email addresses.");
        }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_timeout);
        try
        {
            await SendAsync(message, settings, host, recipients, timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new AlertDeliveryException($"The mail server {host} did not answer in time.");
        }
        catch (AuthenticationException)
        {
            throw new AlertDeliveryException($"TLS with the mail server {host} failed: its certificate is not trusted or is for another name.");
        }
        catch (AdoException error)
        {
            throw new AlertDeliveryException(error.Message);
        }
        catch (Exception error) when (error is SocketException or IOException)
        {
            throw new AlertDeliveryException($"The mail server {host}:{settings.SmtpPort} could not be reached or closed the connection.");
        }
    }

    private async Task SendAsync(AlertMessage message, AlertSettings settings, string host, List<string> recipients, CancellationToken cancellationToken)
    {
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(host, settings.SmtpPort, cancellationToken);
        Stream stream = tcp.GetStream();
        if (settings.SmtpTls == ImplicitTls)
        {
            stream = await EncryptAsync(stream, host, settings.TrustedCaBundlePath, cancellationToken);
        }
        using var first = new Session(stream);
        await first.ExpectAsync(220, "the greeting", cancellationToken);
        var capabilities = await first.CommandAsync("EHLO adopulse", 250, "EHLO", cancellationToken);
        if (settings.SmtpTls != StartTls)
        {
            await DeliverAsync(first, message, settings, recipients, cancellationToken);
            return;
        }
        if (!capabilities.Any(line => line.Length > 4 && line[4..].StartsWith("STARTTLS", StringComparison.OrdinalIgnoreCase)))
        {
            throw new AlertDeliveryException($"The mail server {host} does not offer STARTTLS; AdoPulse never sends mail in plain text.");
        }
        await first.CommandAsync("STARTTLS", 220, "STARTTLS", cancellationToken);
        using var encrypted = new Session(await EncryptAsync(stream, host, settings.TrustedCaBundlePath, cancellationToken));
        await encrypted.CommandAsync("EHLO adopulse", 250, "EHLO", cancellationToken);
        await DeliverAsync(encrypted, message, settings, recipients, cancellationToken);
    }

    /// <summary>Signs in when there is a user name, then sends the message; the session is encrypted by now.</summary>
    private async Task DeliverAsync(Session session, AlertMessage message, AlertSettings settings, List<string> recipients, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrEmpty(settings.SmtpUsername) && settings.SmtpProtectedPassword is { } protectedPassword)
        {
            var plain = Convert.ToBase64String(Encoding.UTF8.GetBytes($"\0{settings.SmtpUsername}\0{secrets.Unprotect(protectedPassword)}"));
            await session.CommandAsync($"AUTH PLAIN {plain}", 235, "sign-in", cancellationToken);
        }
        await session.CommandAsync($"MAIL FROM:<{settings.SmtpFrom}>", 250, "the sender", cancellationToken);
        foreach (var recipient in recipients)
        {
            await session.CommandAsync($"RCPT TO:<{recipient}>", 250, "a recipient", cancellationToken, alsoOk: 251);
        }
        await session.CommandAsync("DATA", 354, "the message", cancellationToken);
        await session.WriteAsync(Compose(message, settings.SmtpFrom!, recipients) + "\r\n.", cancellationToken);
        await session.ExpectAsync(250, "the message", cancellationToken);
        await session.WriteAsync("QUIT", cancellationToken);
    }

    private static async Task<Stream> EncryptAsync(Stream stream, string host, string? bundle, CancellationToken cancellationToken)
    {
        var ssl = new SslStream(stream, leaveInnerStreamOpen: false);
        var options = new SslClientAuthenticationOptions { TargetHost = host };
        if (!string.IsNullOrWhiteSpace(bundle))
        {
            options.RemoteCertificateValidationCallback = TlsValidation.FromBundle(bundle);
        }
        await ssl.AuthenticateAsClientAsync(options, cancellationToken);
        return ssl;
    }

    private static bool IsAddress(string value) =>
        !value.Any(character => character is '\r' or '\n' or '<' or '>' or ',') && MailAddress.TryCreate(value, out var address) && address.Address == value;

    /// <summary>The message: plain headers without line breaks, an encoded subject, and a base64 body.</summary>
    private static string Compose(AlertMessage message, string from, List<string> recipients)
    {
        var alert = message.Alert;
        var verb = message.Event == AlertEngine.Resolved ? "Resolved" : "Opened";
        var subject = Clean($"[AdoPulse] {verb}: {alert.Subject} ({AlertLabels.Of(alert.Condition)})");
        var body = new StringBuilder()
            .Append(CultureInfo.InvariantCulture, $"Alert {message.Event}\r\n\r\n")
            .Append(CultureInfo.InvariantCulture, $"Connection: {Clean(message.Connection)}\r\n")
            .Append(CultureInfo.InvariantCulture, $"Rule: {AlertLabels.Of(alert.Condition)}\r\n")
            .Append(CultureInfo.InvariantCulture, $"About: {Clean(alert.Subject)}\r\n")
            .Append(CultureInfo.InvariantCulture, $"Measured: {Clean(alert.Summary)}\r\n")
            .Append(CultureInfo.InvariantCulture, $"Opened: {alert.OpenedAt:u}\r\n");
        if (alert.ResolvedAt is { } resolved)
        {
            body.Append(CultureInfo.InvariantCulture, $"Resolved: {resolved:u}\r\n");
        }
        var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(body.ToString()));
        var lines = Enumerable.Range(0, (encoded.Length + 75) / 76).Select(index => encoded.Substring(index * 76, Math.Min(76, encoded.Length - (index * 76))));
        return string.Join("\r\n",
            $"From: <{from}>",
            $"To: {string.Join(", ", recipients.Select(recipient => $"<{recipient}>"))}",
            $"Subject: =?utf-8?B?{Convert.ToBase64String(Encoding.UTF8.GetBytes(subject))}?=",
            $"Date: {DateTimeOffset.UtcNow.ToString("r", CultureInfo.InvariantCulture)}",
            $"Message-ID: <{Guid.NewGuid():N}@adopulse>",
            "MIME-Version: 1.0",
            "Content-Type: text/plain; charset=utf-8",
            "Content-Transfer-Encoding: base64",
            "",
            string.Join("\r\n", lines));
    }

    private static string Clean(string value) => value.Replace('\r', ' ').Replace('\n', ' ');

    /// <summary>One SMTP conversation over a stream: commands, and replies checked by their status code.</summary>
    private sealed class Session(Stream stream) : IDisposable
    {
        private readonly StreamReader _reader = new(stream, Encoding.ASCII, false, 4096, leaveOpen: true);

        public void Dispose() => _reader.Dispose();

        public async Task WriteAsync(string line, CancellationToken cancellationToken)
        {
            var bytes = Encoding.UTF8.GetBytes(line + "\r\n");
            await stream.WriteAsync(bytes, cancellationToken);
            await stream.FlushAsync(cancellationToken);
        }

        public async Task<List<string>> CommandAsync(string command, int expected, string what, CancellationToken cancellationToken, int? alsoOk = null)
        {
            await WriteAsync(command, cancellationToken);
            return await ExpectAsync(expected, what, cancellationToken, alsoOk);
        }

        public async Task<List<string>> ExpectAsync(int expected, string what, CancellationToken cancellationToken, int? alsoOk = null)
        {
            var lines = new List<string>();
            while (true)
            {
                var line = await _reader.ReadLineAsync(cancellationToken) ?? throw new IOException("The mail server closed the connection.");
                lines.Add(line);
                if (line.Length < 4 || line[3] != '-')
                {
                    break;
                }
            }
            var last = lines[^1];
            var code = last.Length >= 3 && int.TryParse(last.AsSpan(0, 3), NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : 0;
            if (code != expected && code != alsoOk)
            {
                throw new AlertDeliveryException($"The mail server refused {what} ({code.ToString(CultureInfo.InvariantCulture)}).");
            }
            return lines;
        }
    }
}
