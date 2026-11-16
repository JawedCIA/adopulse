using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace AdoPulse.Api.Documentation;

/// <summary>
/// Rules applied to every operation in the OpenAPI document: it says which role the endpoint needs,
/// and lists the 401 and 403 answers every protected endpoint can give, which the typed results
/// cannot show because the authorization middleware sends them.
/// </summary>
public static class OpenApiConventions
{
    public static void Configure(OpenApiOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.AddOperationTransformer((operation, context, _) =>
        {
            var metadata = context.Description.ActionDescriptor.EndpointMetadata;
            operation.Responses ??= new OpenApiResponses();
            if (metadata.OfType<IAllowAnonymous>().Any())
            {
                operation.Description = "Anyone may call this. It exists only in LocalAccounts mode.";
                return Task.CompletedTask;
            }

            var role = metadata.OfType<IAuthorizeData>().Select(data => data.Policy).LastOrDefault(policy => policy is not null);
            operation.Description = role is null ? "Requires a signed-in user." : $"Requires the {role} role.";
            operation.Responses.TryAdd("401", new OpenApiResponse { Description = "Not signed in." });
            operation.Responses.TryAdd("403", new OpenApiResponse { Description = "Signed in without the required role." });
            return Task.CompletedTask;
        });
    }
}
