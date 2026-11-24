using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace AdoPulse.Api.Tests.Alerting.Support;

/// <summary>
/// A tiny SMTP server for the alert email tests: STARTTLS or implicit TLS with a given certificate, AUTH PLAIN, and
/// one message per connection. It records the commands it saw and the message, and can refuse a recipient.
/// </summary>
public sealed class FakeSmtpServer : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly X509Certificate2 _certificate;
    private readonly bool _implicitTls;
    private readonly bool _offerStartTls;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _loop;

    public FakeSmtpServer(X509Certificate2 certificate, bool implicitTls = false, bool offerStartTls = true, string? refuseRecipient = null)
    {
        _certificate = certificate;
        _implicitTls = implicitTls;
        _offerStartTls = offerStartTls;
        RefuseRecipient = refuseRecipient;
        _listener.Start();
        _loop = Task.Run(AcceptAsync);
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public string? RefuseRecipient { get; }

    private readonly List<string> _commands = [];
    private readonly TaskCompletionSource _sessionEnded = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Every command line received, in order (the AUTH payload kept, to check it): a copy, taken once the session
    /// has ended, because the client sends QUIT without waiting and the server may still be reading it.
    /// </summary>
    public IReadOnlyList<string> Commands
    {
        get
        {
            // A session that never started (the client gave up before connecting) has nothing to wait for.
            _sessionEnded.Task.Wait(TimeSpan.FromSeconds(10));
            lock (_commands)
            {
                return [.. _commands];
            }
        }
    }

    /// <summary>Whether the session was encrypted when MAIL FROM arrived.</summary>
    public bool EncryptedAtMail { get; private set; }

    public string? Message { get; private set; }

    private async Task AcceptAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_stop.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            using (client)
            {
                try
                {
                    await ServeAsync(client.GetStream());
                }
                catch (Exception error) when (error is IOException or System.Security.Authentication.AuthenticationException or ObjectDisposedException)
                {
                }
                finally
                {
                    _sessionEnded.TrySetResult();
                }
            }
        }
    }

    private async Task ServeAsync(Stream network)
    {
        Stream stream = network;
        var encrypted = false;
        if (_implicitTls)
        {
            var ssl = new SslStream(network);
            await ssl.AuthenticateAsServerAsync(_certificate);
            stream = ssl;
            encrypted = true;
        }
        var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, leaveOpen: true);
        var writer = new StreamWriter(stream, Encoding.ASCII, 1024, leaveOpen: true) { NewLine = "\r\n", AutoFlush = true };
        await writer.WriteLineAsync("220 fake.smtp ESMTP ready");
        while (await reader.ReadLineAsync() is { } line)
        {
            lock (_commands)
            {
                _commands.Add(line);
            }
            var verb = line.Split(' ')[0].ToUpperInvariant();
            switch (verb)
            {
                case "EHLO":
                    await writer.WriteLineAsync("250-fake.smtp");
                    if (_offerStartTls && !encrypted)
                    {
                        await writer.WriteLineAsync("250-STARTTLS");
                    }
                    await writer.WriteLineAsync("250 AUTH PLAIN");
                    break;
                case "STARTTLS":
                    await writer.WriteLineAsync("220 go ahead");
                    var ssl = new SslStream(network);
                    await ssl.AuthenticateAsServerAsync(_certificate);
                    stream = ssl;
                    encrypted = true;
                    reader = new StreamReader(stream, Encoding.ASCII, false, 1024, leaveOpen: true);
                    writer = new StreamWriter(stream, Encoding.ASCII, 1024, leaveOpen: true) { NewLine = "\r\n", AutoFlush = true };
                    break;
                case "AUTH":
                    await writer.WriteLineAsync("235 authenticated");
                    break;
                case "MAIL":
                    EncryptedAtMail = encrypted;
                    await writer.WriteLineAsync("250 ok");
                    break;
                case "RCPT":
                    await writer.WriteLineAsync(RefuseRecipient is not null && line.Contains(RefuseRecipient, StringComparison.OrdinalIgnoreCase)
                        ? "550 no such user" : "250 ok");
                    break;
                case "DATA":
                    await writer.WriteLineAsync("354 send it");
                    var message = new StringBuilder();
                    while (await reader.ReadLineAsync() is { } body && body != ".")
                    {
                        message.Append(body).Append("\r\n");
                    }
                    Message = message.ToString();
                    await writer.WriteLineAsync("250 queued");
                    break;
                case "QUIT":
                    await writer.WriteLineAsync("221 bye");
                    return;
                default:
                    await writer.WriteLineAsync("502 command not recognized");
                    break;
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        try
        {
            await _loop;
        }
        catch (OperationCanceledException)
        {
        }
        _stop.Dispose();
    }
}
