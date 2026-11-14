namespace AdoPulse.MockAdo.Simulation;

/// <summary>A scenario failed to load. Every problem is listed, each starting with its field path.</summary>
public sealed class ScenarioValidationException : Exception
{
    public ScenarioValidationException()
        : this([])
    {
    }

    public ScenarioValidationException(string message)
        : this([message])
    {
    }

    public ScenarioValidationException(string message, Exception innerException)
        : base(message, innerException)
    {
        Errors = [message];
    }

    public ScenarioValidationException(IReadOnlyList<string> errors)
        : base(Describe(errors))
    {
        Errors = errors;
    }

    public IReadOnlyList<string> Errors { get; }

    private static string Describe(IReadOnlyList<string> errors) =>
        "The scenario is invalid:" + string.Concat(errors.Select(error => $"{Environment.NewLine}  - {error}"));
}
