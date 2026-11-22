namespace AdoPulse.MockAdo.Protocol;

/// <summary>
/// Every error the mock returns, in one place. The real messages and typeKeys for these cases
/// are not confirmed by Microsoft docs, so each one is a clearly marked placeholder listed under
/// "Open questions" in docs/MOCK-ADO.md, to be checked in the validation sprint.
/// </summary>
public static class AdoErrors
{
    public static IResult CollectionNotFound(string collection) => Result(
        StatusCodes.Status404NotFound,
        $"The collection '{collection}' was not found.",
        "PlaceholderCollectionNotFound");

    public static IResult RouteNotFound() => Result(
        StatusCodes.Status404NotFound,
        "The requested API resource was not found.",
        "PlaceholderApiRouteNotFound");

    public static IResult ApiVersionMissing() => Result(
        StatusCodes.Status400BadRequest,
        "No api-version was supplied. Pass api-version=7.0 in the query string or the Accept header.",
        "PlaceholderApiVersionMissing");

    public static IResult ApiVersionUnsupported(string version) => Result(
        StatusCodes.Status400BadRequest,
        $"The requested REST API version '{version}' is not supported. This server supports 7.0.",
        "PlaceholderApiVersionUnsupported");

    public static IResult WorkItemTypeNotFound(string type) => Result(
        StatusCodes.Status404NotFound,
        $"The work item type '{type}' does not exist in this project.",
        "PlaceholderWorkItemTypeNotFound");

    public static IResult AttachmentNotFound(string id) => Result(
        StatusCodes.Status404NotFound,
        $"The attachment '{id}' was not found.",
        "PlaceholderAttachmentNotFound");

    public static IResult EnvironmentNotFound(string environment) => Result(
        StatusCodes.Status404NotFound,
        $"The environment '{environment}' was not found.",
        "PlaceholderEnvironmentNotFound");

    public static IResult TeamNotFound(string team) => Result(
        StatusCodes.Status404NotFound,
        $"The team '{team}' was not found.",
        "PlaceholderTeamNotFound");

    public static IResult RepositoryNotFound(string repository) => Result(
        StatusCodes.Status404NotFound,
        $"The repository '{repository}' was not found.",
        "PlaceholderRepositoryNotFound");

    public static IResult PullRequestNotFound(string pullRequestId) => Result(
        StatusCodes.Status404NotFound,
        $"The pull request '{pullRequestId}' was not found.",
        "PlaceholderPullRequestNotFound");

    public static IResult ProjectNotFound(string project) => Result(
        StatusCodes.Status404NotFound,
        $"The project '{project}' was not found.",
        "PlaceholderProjectNotFound");

    public static IResult PoolNotFound(string poolId) => Result(
        StatusCodes.Status404NotFound,
        $"The agent pool '{poolId}' was not found.",
        "PlaceholderPoolNotFound");

    public static IResult BuildNotFound(string buildId) => Result(
        StatusCodes.Status404NotFound,
        $"The build '{buildId}' was not found.",
        "PlaceholderBuildNotFound");

    public static IResult TimelineNotFound(string timelineId) => Result(
        StatusCodes.Status404NotFound,
        $"The timeline '{timelineId}' was not found.",
        "PlaceholderTimelineNotFound");

    public static IResult InvalidParameter(string message) => Result(
        StatusCodes.Status400BadRequest,
        message,
        "PlaceholderInvalidParameter");

    public static IResult InvalidPaging(string message) => Result(
        StatusCodes.Status400BadRequest,
        message,
        "PlaceholderInvalidPagingParameter");

    public static IResult WiqlNotSupported(string reason) => Result(
        StatusCodes.Status400BadRequest,
        $"The WIQL query is not supported by the mock (see the WIQL subset in docs/MOCK-ADO.md): {reason}",
        "PlaceholderWiqlNotSupported");

    public static IResult WiqlTooManyResults(int count) => Result(
        StatusCodes.Status400BadRequest,
        $"The query returned {count.ToString(System.Globalization.CultureInfo.InvariantCulture)} work items, more than the limit of 20,000. Narrow the query, for example by created date ranges.",
        "PlaceholderWiqlTooManyResults");

    public static IResult TooManyWorkItemIds(int count) => Result(
        StatusCodes.Status400BadRequest,
        $"The request asks for {count.ToString(System.Globalization.CultureInfo.InvariantCulture)} work items; at most 200 ids are allowed.",
        "PlaceholderTooManyWorkItemIds");

    public static IResult WorkItemNotFound(string id) => Result(
        StatusCodes.Status404NotFound,
        $"The work item '{id}' does not exist.",
        "PlaceholderWorkItemNotFound");

    /// <summary>Body for unexpected failures. Deliberately says nothing about the cause.</summary>
    public static AdoError Unexpected { get; } = AdoError.Create(
        "The mock Azure DevOps Server could not process the request.",
        "PlaceholderUnexpectedError");

    private static IResult Result(int statusCode, string message, string typeKey) =>
        Results.Json(AdoError.Create(message, typeKey), statusCode: statusCode);
}
