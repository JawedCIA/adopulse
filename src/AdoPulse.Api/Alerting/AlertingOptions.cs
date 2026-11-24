using Microsoft.Extensions.Options;

namespace AdoPulse.Api.Alerting;

/// <summary>Alerting (F-061), section Alerting.</summary>
public sealed class AlertingOptions
{
    public const string SectionName = "Alerting";

    /// <summary>Whether the evaluator runs on a timer in this process.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>How often the rules are checked; 10 to 3600 seconds.</summary>
    public int IntervalSeconds { get; set; } = 60;

    /// <summary>Notifications per channel per hour before more are dropped (and counted); 1 to 1000.</summary>
    public int MaxPerChannelPerHour { get; set; } = 30;
}

public sealed class AlertingOptionsValidator : IValidateOptions<AlertingOptions>
{
    public ValidateOptionsResult Validate(string? name, AlertingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var errors = new List<string>();
        if (options.IntervalSeconds is < 10 or > 3600)
        {
            errors.Add("Alerting:IntervalSeconds must be between 10 and 3600.");
        }
        if (options.MaxPerChannelPerHour is < 1 or > 1000)
        {
            errors.Add("Alerting:MaxPerChannelPerHour must be between 1 and 1000.");
        }
        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
