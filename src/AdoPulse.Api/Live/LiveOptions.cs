using Microsoft.Extensions.Options;

namespace AdoPulse.Api.Live;

/// <summary>Live updates (F-026), section Live.</summary>
public sealed class LiveOptions
{
    public const string SectionName = "Live";

    /// <summary>Whether the watcher looks for finished collector runs in this process.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>How often finished runs are looked for; 1 to 60 seconds.</summary>
    public int IntervalSeconds { get; set; } = 3;
}

public sealed class LiveOptionsValidator : IValidateOptions<LiveOptions>
{
    public ValidateOptionsResult Validate(string? name, LiveOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return options.IntervalSeconds is < 1 or > 60
            ? ValidateOptionsResult.Fail("Live:IntervalSeconds must be between 1 and 60.")
            : ValidateOptionsResult.Success;
    }
}
