using System.Buffers.Text;
using System.Globalization;
using System.Text;

namespace AdoPulse.MockAdo.Protocol;

/// <summary>
/// Shared paging for list endpoints: <c>$top</c> caps the page, and an opaque continuation token
/// (returned in <c>x-ms-continuationtoken</c>) resumes where the last page ended.
/// Clients must treat the token as opaque; ADO's own token format differs per endpoint.
/// </summary>
public static class Paging
{
    private const string TokenPrefix = "offset:";

    public static PagingResult<T> Paginate<T>(
        IReadOnlyList<T> items, string? top, string? continuationToken, int defaultPageSize)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentOutOfRangeException.ThrowIfLessThan(defaultPageSize, 1);

        var pageSize = defaultPageSize;
        if (top is not null && !TryParsePositive(top, out pageSize))
        {
            return Invalid<T>($"The value '{top}' for $top is not valid. Use a whole number of at least 1.");
        }

        var offset = 0;
        if (continuationToken is not null && !TryDecode(continuationToken, out offset))
        {
            return Invalid<T>("The continuation token is not valid.");
        }

        var page = items.Skip(offset).Take(pageSize).ToList();
        var next = offset + page.Count;
        return new PagingResult<T>(page, next < items.Count ? Encode(next) : null, null);
    }

    private static PagingResult<T> Invalid<T>(string error) => new([], null, error);

    private static bool TryParsePositive(string value, out int result) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out result) && result >= 1;

    private static string Encode(int offset) =>
        Base64Url.EncodeToString(Encoding.UTF8.GetBytes(TokenPrefix + offset.ToString(CultureInfo.InvariantCulture)));

    private static bool TryDecode(string token, out int offset)
    {
        offset = 0;
        if (token.Length == 0 || !Base64Url.IsValid(token))
        {
            return false;
        }

        var text = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(token));
        return text.StartsWith(TokenPrefix, StringComparison.Ordinal)
            && int.TryParse(text.AsSpan(TokenPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out offset);
    }
}
