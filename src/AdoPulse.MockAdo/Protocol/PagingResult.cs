namespace AdoPulse.MockAdo.Protocol;

/// <summary>One page of items, the token for the next page (null on the last page), or an error.</summary>
public sealed record PagingResult<T>(IReadOnlyList<T> Items, string? ContinuationToken, string? Error);
