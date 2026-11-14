using System.Net;
using System.Text;
using AdoPulse.MockAdo.Protocol;
using Microsoft.AspNetCore.Http;

namespace AdoPulse.MockAdo.Tests.Protocol;

[Trait("Category", "Integration")]
public sealed class ListResultTests(MockAdoFactory factory) : IClassFixture<MockAdoFactory>
{
    [Fact]
    public async Task Writes_the_envelope_and_continuation_header_when_more_items_exist()
    {
        var (context, body) = NewContext("?$top=2");

        await ListResult.Page(context, [1, 2, 3]).ExecuteAsync(context);

        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
        Assert.Equal("""{"count":2,"value":[1,2]}""", body());
        Assert.False(string.IsNullOrEmpty(context.Response.Headers[ListResult.ContinuationHeader]));
    }

    [Fact]
    public async Task Follows_the_token_to_the_last_page_which_has_no_header()
    {
        var (first, _) = NewContext("?$top=2");
        await ListResult.Page(first, [1, 2, 3]).ExecuteAsync(first);
        string token = first.Response.Headers[ListResult.ContinuationHeader]!;

        var (second, body) = NewContext($"?$top=2&continuationToken={Uri.EscapeDataString(token)}");
        await ListResult.Page(second, [1, 2, 3]).ExecuteAsync(second);

        Assert.Equal("""{"count":1,"value":[3]}""", body());
        Assert.False(second.Response.Headers.ContainsKey(ListResult.ContinuationHeader));
    }

    [Theory]
    [InlineData("$top=abc")]
    [InlineData("$top=0")]
    [InlineData("continuationToken=garbage")]
    public async Task Invalid_paging_parameters_return_ado_400_over_http(string query)
    {
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.GetAsync(
            $"/DefaultCollection/_apis/projects?api-version=7.0&{query}", TestContext.Current.CancellationToken);

        await AdoErrorAssert.IsAdoErrorAsync(response, HttpStatusCode.BadRequest);
    }

    private (DefaultHttpContext Context, Func<string> Body) NewContext(string query)
    {
        var stream = new MemoryStream();
        var context = new DefaultHttpContext { RequestServices = factory.Services };
        context.Request.QueryString = new QueryString(query);
        context.Response.Body = stream;
        return (context, () => Encoding.UTF8.GetString(stream.ToArray()));
    }
}
