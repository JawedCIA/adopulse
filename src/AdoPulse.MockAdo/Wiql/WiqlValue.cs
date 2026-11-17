namespace AdoPulse.MockAdo.Wiql;

/// <summary>
/// One value on the right of a condition. Only the members for its <see cref="Kind"/> are set:
/// <see cref="Text"/> for strings, <see cref="Number"/> for numbers, <see cref="Date"/> (UTC) and
/// <see cref="HasTime"/> for dates, and <see cref="DaysBeforeToday"/> for <c>@today - N</c>.
/// </summary>
public sealed record WiqlValue(
    WiqlValueKind Kind,
    string Text = "",
    long Number = 0,
    DateTimeOffset Date = default,
    bool HasTime = false,
    int DaysBeforeToday = 0);
