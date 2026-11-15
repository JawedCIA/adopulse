using AdoPulse.Api.Security;
using Microsoft.AspNetCore.Http;

namespace AdoPulse.Api.Tests.Security;

public sealed class AntiforgeryHeaderTests
{
    private static async Task<(object? Result, bool NextCalled)> InvokeAsync(string? headerValue)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = "POST";
        if (headerValue is not null)
        {
            context.Request.Headers[AntiforgeryHeader.Name] = headerValue;
        }
        var nextCalled = false;
        var result = await new AntiforgeryHeaderFilter().InvokeAsync(
            EndpointFilterInvocationContext.Create(context),
            _ =>
            {
                nextCalled = true;
                return ValueTask.FromResult<object?>(Results.Ok());
            });
        return (result, nextCalled);
    }

    [Fact]
    public async Task Requests_with_the_header_pass()
    {
        var (_, nextCalled) = await InvokeAsync(AntiforgeryHeader.Value);

        Assert.True(nextCalled);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0")]
    public async Task Requests_without_the_header_are_rejected_with_a_problem(string? headerValue)
    {
        var (result, nextCalled) = await InvokeAsync(headerValue);

        Assert.False(nextCalled);
        var problem = Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>(result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
    }
}
