namespace AdoPulse.MockAdo.Protocol;

/// <summary>ADO's list response: <c>{ "count": n, "value": [ ... ] }</c>.</summary>
public sealed record ListEnvelope<T>(int Count, IReadOnlyList<T> Value);
