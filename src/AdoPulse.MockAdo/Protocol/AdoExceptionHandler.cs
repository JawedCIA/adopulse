using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;

namespace AdoPulse.MockAdo.Protocol;

/// <summary>
/// Turns any unhandled exception into an ADO-style 500 that reveals nothing about the cause.
/// The exception itself is logged by the exception handler middleware.
/// </summary>
public static class AdoExceptionHandler
{
    public static Task HandleAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var json = context.RequestServices.GetRequiredService<IOptions<JsonOptions>>().Value.SerializerOptions;
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        return context.Response.WriteAsJsonAsync(AdoErrors.Unexpected, json, context.RequestAborted);
    }
}
