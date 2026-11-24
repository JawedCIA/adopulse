using System.Text;
using AdoPulse.Api.Alerting;
using AdoPulse.Api.Tests.Alerting.Support;
using AdoPulse.Data;

namespace AdoPulse.Api.Tests.Alerting;

/// <summary>F-061 criteria 4 and 6: email over STARTTLS or implicit TLS, never plain text, within the delivery rules.</summary>
[Trait("Category", "Integration")]
public sealed class EmailChannelTests : IDisposable
{
    private const string Password = "example-smtp-password-for-tests";

    private readonly AlertCertificates _certificates = new();

    public void Dispose() => _certificates.Dispose();

    private static AlertMessage Message(string kind = AlertEngine.Opened, string subject = "Linux") => new(kind, new Alert
    {
        Id = 42,
        Condition = AlertConditions.IdleAgents,
        SubjectKey = "pool-1",
        Subject = subject,
        Summary = "Linux: 0 of 6 agents idle",
        OpenedAt = new DateTimeOffset(2026, 11, 23, 9, 0, 0, TimeSpan.Zero),
    }, "Prod ADO", ["ops@example.local", "lead@example.local"]);

    private AlertSettings Smtp(int port, string tls = "startTls", string? bundle = "use") => new()
    {
        SmtpHost = "localhost",
        SmtpPort = port,
        SmtpTls = tls,
        SmtpFrom = "adopulse@example.local",
        SmtpUsername = "adopulse",
        SmtpProtectedPassword = "x",
        TrustedCaBundlePath = bundle == "use" ? _certificates.CaBundlePath : bundle,
    };

    private static EmailChannel Email() => new(new FixedSecrets(Password));

    [Fact]
    public async Task Email_goes_over_starttls_with_auth_to_every_recipient()
    {
        await using var server = new FakeSmtpServer(_certificates.Server);

        await Email().SendAsync(Message(), Smtp(server.Port), TestContext.Current.CancellationToken);

        Assert.True(server.EncryptedAtMail);
        var commands = server.Commands.Select(command => command.Split(' ')[0].ToUpperInvariant()).ToList();
        Assert.Equal(["EHLO", "STARTTLS", "EHLO", "AUTH", "MAIL", "RCPT", "RCPT", "DATA", "QUIT"], commands);
        var auth = Encoding.UTF8.GetString(Convert.FromBase64String(server.Commands.Single(command => command.StartsWith("AUTH", StringComparison.Ordinal)).Split(' ')[2]));
        Assert.Equal($"\0adopulse\0{Password}", auth);
        Assert.Contains("MAIL FROM:<adopulse@example.local>", server.Commands);
        Assert.Contains("RCPT TO:<lead@example.local>", server.Commands);
        Assert.Contains("Subject: =?utf-8?B?", server.Message, StringComparison.Ordinal);
        var body = Encoding.UTF8.GetString(Convert.FromBase64String(string.Concat(server.Message!.Split("\r\n\r\n", 2)[1].Split("\r\n"))));
        Assert.Contains("Linux: 0 of 6 agents idle", body, StringComparison.Ordinal);
        Assert.Contains("Connection: Prod ADO", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Email_goes_over_implicit_tls()
    {
        await using var server = new FakeSmtpServer(_certificates.Server, implicitTls: true);

        await Email().SendAsync(Message(), Smtp(server.Port, "implicit"), TestContext.Current.CancellationToken);

        Assert.True(server.EncryptedAtMail);
        Assert.DoesNotContain(server.Commands, command => command.StartsWith("STARTTLS", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_server_without_starttls_is_refused_before_anything_is_sent_in_plain_text()
    {
        await using var server = new FakeSmtpServer(_certificates.Server, offerStartTls: false);

        var error = await Assert.ThrowsAsync<AlertDeliveryException>(() => Email().SendAsync(Message(), Smtp(server.Port), TestContext.Current.CancellationToken));

        Assert.Contains("does not offer STARTTLS", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(server.Commands, command => command.StartsWith("AUTH", StringComparison.Ordinal) || command.StartsWith("MAIL", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_certificate_for_another_name_or_from_an_untrusted_ca_is_refused()
    {
        await using var wrongName = new FakeSmtpServer(_certificates.OtherName);
        await using var untrusted = new FakeSmtpServer(_certificates.Server);

        var name = await Assert.ThrowsAsync<AlertDeliveryException>(() => Email().SendAsync(Message(), Smtp(wrongName.Port), TestContext.Current.CancellationToken));
        var trust = await Assert.ThrowsAsync<AlertDeliveryException>(() => Email().SendAsync(Message(), Smtp(untrusted.Port, bundle: null), TestContext.Current.CancellationToken));

        Assert.Contains("TLS", name.Message, StringComparison.Ordinal);
        Assert.Contains("TLS", trust.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(untrusted.Commands, command => command.StartsWith("AUTH", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_refused_recipient_fails_with_its_code_and_header_lines_cannot_be_injected()
    {
        await using var refusing = new FakeSmtpServer(_certificates.Server, refuseRecipient: "lead@");
        await using var server = new FakeSmtpServer(_certificates.Server);

        var error = await Assert.ThrowsAsync<AlertDeliveryException>(() => Email().SendAsync(Message(), Smtp(refusing.Port), TestContext.Current.CancellationToken));
        await Email().SendAsync(Message(subject: "Linux\r\nBcc: attacker@example.local"), Smtp(server.Port), TestContext.Current.CancellationToken);

        Assert.Contains("550", error.Message, StringComparison.Ordinal);
        // Inside the encoded body too, a value keeps to its own line.
        var body = Encoding.UTF8.GetString(Convert.FromBase64String(string.Concat(server.Message!.Split("\r\n\r\n", 2)[1].Split("\r\n"))));
        Assert.Contains("About: Linux  Bcc: attacker@example.local\r\n", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Bcc:", server.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(server.Commands, command => command.Contains("attacker", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Email_needs_a_host_a_sender_and_recipients_and_never_plain_text()
    {
        var email = Email();

        Assert.True(email.IsConfigured(Smtp(25)));
        var noHost = Smtp(25);
        noHost.SmtpHost = null;
        Assert.False(email.IsConfigured(noHost));
        Assert.False(email.IsConfigured(new AlertSettings { SmtpHost = "mail", SmtpFrom = "a@b", SmtpTls = "none" }));
        Assert.False(email.IsOn(new AlertRule { Condition = "platform", Email = true }));
        Assert.True(email.IsOn(new AlertRule { Condition = "platform", Email = true, Recipients = "ops@example.local" }));
    }

    private sealed class FixedSecrets(string value) : IAlertSecrets
    {
        public string Protect(string secret) => "protected";

        public string Unprotect(string protectedSecret) => value;
    }
}
