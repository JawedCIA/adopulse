using AdoPulse.Data;

namespace AdoPulse.Api.Alerting;

/// <summary>What a notification says (F-061): the alert, whether it opened or resolved, and for which connection.</summary>
public sealed record AlertMessage(string Event, Alert Alert, string Connection, IReadOnlyList<string> Recipients);

/// <summary>A failed delivery, with a message AdoPulse wrote (never a secret, a header, or a server's reply).</summary>
public sealed class AlertDeliveryException(string message) : Exception(message)
{
    public AlertDeliveryException()
        : this("The notification could not be delivered.")
    {
    }

    public AlertDeliveryException(string message, Exception inner)
        : this(message) => _ = inner;
}

/// <summary>A way out for alerts (email, webhook): whether it is set up, and sending one message.</summary>
public interface IAlertChannel
{
    /// <summary>email or webhook.</summary>
    string Name { get; }

    /// <summary>Whether the settings hold what this channel needs.</summary>
    bool IsConfigured(AlertSettings settings);

    /// <summary>Whether the rule sends on this channel.</summary>
    bool IsOn(AlertRule rule);

    /// <summary>Sends one message; failures are an <see cref="AlertDeliveryException"/>.</summary>
    Task SendAsync(AlertMessage message, AlertSettings settings, CancellationToken cancellationToken);
}
