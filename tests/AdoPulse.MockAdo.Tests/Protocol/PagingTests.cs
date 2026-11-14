using AdoPulse.MockAdo.Protocol;

namespace AdoPulse.MockAdo.Tests.Protocol;

public sealed class PagingTests
{
    private static readonly int[] _items = [1, 2, 3, 4, 5];

    [Fact]
    public void Uses_the_default_page_size_without_top()
    {
        var page = Paging.Paginate(_items, top: null, continuationToken: null, defaultPageSize: 3);

        Assert.Null(page.Error);
        Assert.Equal([1, 2, 3], page.Items);
        Assert.NotNull(page.ContinuationToken);
    }

    [Fact]
    public void Top_caps_the_page_size()
    {
        var page = Paging.Paginate(_items, top: "2", continuationToken: null, defaultPageSize: 100);

        Assert.Equal([1, 2], page.Items);
        Assert.NotNull(page.ContinuationToken);
    }

    [Fact]
    public void Resumes_from_the_continuation_token_until_the_last_page()
    {
        var first = Paging.Paginate(_items, "2", null, 100);
        var second = Paging.Paginate(_items, "2", first.ContinuationToken, 100);
        var last = Paging.Paginate(_items, "2", second.ContinuationToken, 100);

        Assert.Equal([3, 4], second.Items);
        Assert.Equal([5], last.Items);
        Assert.Null(last.ContinuationToken);
    }

    [Fact]
    public void Returns_no_token_when_everything_fits()
    {
        var page = Paging.Paginate(_items, "5", null, 100);

        Assert.Equal(_items, page.Items);
        Assert.Null(page.ContinuationToken);
    }

    [Fact]
    public void Returns_an_empty_page_without_token_for_an_empty_list()
    {
        var page = Paging.Paginate(Array.Empty<int>(), null, null, 100);

        Assert.Null(page.Error);
        Assert.Empty(page.Items);
        Assert.Null(page.ContinuationToken);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("abc")]
    [InlineData("2.5")]
    public void Rejects_an_invalid_top(string top)
    {
        var page = Paging.Paginate(_items, top, null, 100);

        Assert.NotNull(page.Error);
        Assert.Empty(page.Items);
    }

    [Theory]
    [InlineData("not a token")]
    [InlineData("b2Zmc2V0Oi0x")] // "offset:-1"
    [InlineData("aGVsbG8")] // "hello"
    [InlineData("")]
    public void Rejects_a_malformed_continuation_token(string token)
    {
        var page = Paging.Paginate(_items, null, token, 100);

        Assert.NotNull(page.Error);
        Assert.Empty(page.Items);
    }
}
