using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace AdoPulse.Api.Security;

/// <summary>
/// One global limiter, so every endpoint and hub is covered: a fixed window per signed-in user,
/// or per client IP when anonymous. Rejections are 429 problems with Retry-After.
/// Behind a reverse proxy, the client IP needs forwarded headers configured (F-064).
/// </summary>
public static class RateLimiting
{
    public static IServiceCollection AddAdoPulseRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<RateLimitingOptions>()
            .Bind(configuration.GetSection(RateLimitingOptions.SectionName))
            .Validate(options => options.PermitLimit >= 1, "RateLimiting:PermitLimit must be at least 1.")
            .Validate(options => options.WindowSeconds >= 1, "RateLimiting:WindowSeconds must be at least 1.")
            .Validate(options => options.ConnectionTestPermitLimit >= 1, "RateLimiting:ConnectionTestPermitLimit must be at least 1.")
            .Validate(options => options.AccessPermitLimit >= 1, "RateLimiting:AccessPermitLimit must be at least 1.")
            .ValidateOnStart();

        services.AddRateLimiter(limiter =>
        {
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            limiter.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
            {
                var options = context.RequestServices.GetRequiredService<IOptions<RateLimitingOptions>>().Value;
                var key = context.User.Identity is { IsAuthenticated: true, Name: { } name }
                    ? $"user:{name}"
                    : $"ip:{context.Connection.RemoteIpAddress}";
                return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = options.PermitLimit,
                    Window = TimeSpan.FromSeconds(options.WindowSeconds),
                    QueueLimit = 0,
                });
            });
            // Sign-in also has its own, much smaller window per client IP (LocalAccounts mode).
            limiter.AddPolicy(AdoPulse.Api.Auth.LocalAccounts.AuthEndpoints.SignInRateLimitPolicy, context =>
            {
                var settings = context.RequestServices.GetRequiredService<IOptions<AdoPulse.Api.Auth.LocalAccounts.LocalAccountOptions>>().Value;
                return RateLimitPartition.GetFixedWindowLimiter($"sign-in:{context.Connection.RemoteIpAddress}", _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = settings.SignInPermitLimit,
                    Window = TimeSpan.FromSeconds(settings.SignInWindowSeconds),
                    QueueLimit = 0,
                });
            });
            // Test connection reaches out to Azure DevOps, so it has its own small window per user.
            limiter.AddPolicy(RateLimitingOptions.ConnectionTestPolicy, context =>
            {
                var settings = context.RequestServices.GetRequiredService<IOptions<RateLimitingOptions>>().Value;
                return RateLimitPartition.GetFixedWindowLimiter($"connection-test:{context.User.Identity?.Name}", _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = settings.ConnectionTestPermitLimit,
                    Window = TimeSpan.FromSeconds(settings.WindowSeconds),
                    QueueLimit = 0,
                });
            });
            // The Access page (F-052) reads Azure DevOps live, so it has its own window per user too.
            limiter.AddPolicy(RateLimitingOptions.AccessPolicy, context =>
            {
                var settings = context.RequestServices.GetRequiredService<IOptions<RateLimitingOptions>>().Value;
                return RateLimitPartition.GetFixedWindowLimiter($"access:{context.User.Identity?.Name}", _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = settings.AccessPermitLimit,
                    Window = TimeSpan.FromSeconds(settings.WindowSeconds),
                    QueueLimit = 0,
                });
            });
            limiter.OnRejected = async (rejection, cancellationToken) =>
            {
                var response = rejection.HttpContext.Response;
                var retryAfter = rejection.Lease.TryGetMetadata(MetadataName.RetryAfter, out var wait)
                    ? Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds))
                    : 1;
                response.Headers.RetryAfter = retryAfter.ToString(CultureInfo.InvariantCulture);
                await Results.Problem(
                        title: "Too many requests",
                        detail: "Slow down and try again after the time in the Retry-After header.",
                        statusCode: StatusCodes.Status429TooManyRequests)
                    .ExecuteAsync(rejection.HttpContext);
            };
        });
        return services;
    }
}
