namespace AdoPulse.MockAdo.Wiql;

/// <summary>The data type of a work item field, which decides the literals and macros a condition may use.</summary>
public enum WiqlFieldKind
{
    Text,
    WholeNumber,
    DateTime,
}
