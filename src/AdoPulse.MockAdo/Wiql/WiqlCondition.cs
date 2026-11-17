namespace AdoPulse.MockAdo.Wiql;

/// <summary><c>[field] operator value</c>, or <c>[field] IN (value, ...)</c> with several values.</summary>
public sealed record WiqlCondition(WorkItemField Field, WiqlOperator Operator, IReadOnlyList<WiqlValue> Values);
