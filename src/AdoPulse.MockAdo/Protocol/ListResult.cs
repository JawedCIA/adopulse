namespace AdoPulse.MockAdo.Protocol;

/// <summary>Writes a page as ADO's <c>{ "count", "value" }</c> envelope plus the continuation header.</summary>
public static class ListResult
{
    public const string ContinuationHeader = "x-ms-continuationtoken";
    public const int DefaultPageSize = 100;

    /// <summary>Pages <paramref name="items"/> using the request's <c>$top</c> (or <paramref name="topName"/>) and <c>continuationToken</c>.</summary>
    public static IResult Page<T>(HttpContext context, IReadOnlyList<T> items, int defaultPageSize = DefaultPageSize, string topName = "$top")
    {
        ArgumentNullException.ThrowIfNull(context);

        var query = context.Request.Query;
        var page = Paging.Paginate(items, Optional(query[topName]), Optional(query["continuationToken"]), defaultPageSize);
        if (page.Error is not null)
        {
            return AdoErrors.InvalidPaging(page.Error);
        }

        if (page.ContinuationToken is not null)
        {
            context.Response.Headers[ContinuationHeader] = page.ContinuationToken;
        }
        return Results.Json(new ListEnvelope<T>(page.Items.Count, page.Items));
    }

    private static string? Optional(Microsoft.Extensions.Primitives.StringValues values) =>
        values.Count == 0 ? null : values[0];
}
