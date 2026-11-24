using System.Net;
using System.Net.Http.Json;
using System.Security.Authentication;
using AdoPulse.AzureDevOps;
using AdoPulse.AzureDevOps.Http;
using AdoPulse.Data;

namespace AdoPulse.Api.Alerting;

/// <summary>
/// The alert webhook (F-061): an HTTPS POST of the alert as JSON to the configured URL only, with the secret, when
/// set, in <c>X-AdoPulse-Webhook-Secret</c>. Redirects are never followed; a server error, 429, network error, or
/// timeout is tried once more; TLS is validated as for connections (<see cref="TlsValidation"/>). Errors never carry
/// the secret or the server's reply, only its status code.
/// </summary>
public sealed class WebhookChannel(IAlertSecrets secrets, TimeSpan timeout) : IAlertChannel
{
    public const string ChannelName = "webhook";
    public const string SecretHeader = "X-AdoPulse-Webhook-Secret";

    public string Name => ChannelName;

    public bool IsConfigured(AlertSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return Uri.TryCreate(settings.WebhookUrl, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttps;
    }

    public bool IsOn(AlertRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return rule.Webhook;
    }

    public async Task SendAsync(AlertMessage message, AlertSettings settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(settings);
        if (!IsConfigured(settings))
        {
            throw new AlertDeliveryException("The webhook URL must be an https URL.");
        }
        var url = new Uri(settings.WebhookUrl!);
        using var handler = new SocketsHttpHandler { AllowAutoRedirect = false, ConnectTimeout = timeout, UseCookies = false, UseProxy = false };
        if (!string.IsNullOrWhiteSpace(settings.TrustedCaBundlePath))
        {
            try
            {
                handler.SslOptions.RemoteCertificateValidationCallback = TlsValidation.FromBundle(settings.TrustedCaBundlePath);
            }
            catch (AdoException error)
            {
                throw new AlertDeliveryException(error.Message);
            }
        }
        using var client = new HttpClient(handler) { Timeout = timeout };
        var body = new
        {
            @event = message.Event,
            connection = message.Connection,
            sentAt = DateTimeOffset.UtcNow,
            alert = new
            {
                id = message.Alert.Id,
                condition = message.Alert.Condition,
                rule = AlertLabels.Of(message.Alert.Condition),
                subject = message.Alert.Subject,
                summary = message.Alert.Summary,
                openedAt = message.Alert.OpenedAt,
                resolvedAt = message.Alert.ResolvedAt,
                acknowledgedAt = message.Alert.AcknowledgedAt,
            },
        };

        for (var attempt = 1; ; attempt++)
        {
            var last = attempt == 2;
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
                if (settings.WebhookProtectedSecret is { } protectedSecret)
                {
                    request.Headers.TryAddWithoutValidation(SecretHeader, secrets.Unprotect(protectedSecret));
                }
                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                var code = (int)response.StatusCode;
                if (response.IsSuccessStatusCode)
                {
                    return;
                }
                if (code is >= 300 and < 400)
                {
                    throw new AlertDeliveryException($"The webhook answered with a redirect ({code}); redirects are not followed. Check the URL.");
                }
                if (last || !(code >= 500 || response.StatusCode == HttpStatusCode.TooManyRequests))
                {
                    throw new AlertDeliveryException($"The webhook answered {code}.");
                }
            }
            catch (HttpRequestException error) when (error.InnerException is AuthenticationException)
            {
                throw new AlertDeliveryException($"TLS with the webhook host {url.Host} failed: its certificate is not trusted or is for another name.");
            }
            catch (HttpRequestException) when (!last)
            {
            }
            catch (HttpRequestException)
            {
                throw new AlertDeliveryException($"The webhook host {url.Host} could not be reached.");
            }
            catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested && !last)
            {
            }
            catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new AlertDeliveryException($"The webhook host {url.Host} did not answer in time.");
            }
        }
    }
}
