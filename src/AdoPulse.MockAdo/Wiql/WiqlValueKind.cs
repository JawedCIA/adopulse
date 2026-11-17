namespace AdoPulse.MockAdo.Wiql;

public enum WiqlValueKind
{
    /// <summary>A quoted string, for a string field.</summary>
    Text,

    /// <summary>A whole number, for an integer field.</summary>
    Number,

    /// <summary>A quoted ISO 8601 date or date and time, for a date field.</summary>
    Date,

    /// <summary>The <c>@project</c> macro: the project in the request route.</summary>
    Project,

    /// <summary>The <c>@today</c> macro, optionally minus a number of days: midnight UTC of the simulated day.</summary>
    Today,
}
