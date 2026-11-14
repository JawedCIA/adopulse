using System.Text.Json.Serialization;

namespace AdoPulse.MockAdo.Protocol;

/// <summary>
/// The error body ADO returns, for example:
/// <c>{"$id":"1","innerException":null,"message":"TF200016: ...","typeName":"...ProjectDoesNotExistException, ...",
/// "typeKey":"ProjectDoesNotExistException","errorCode":0,"eventId":3000}</c>.
/// Field list from docs/MOCK-ADO.md; values per case are in <see cref="AdoErrors"/>.
/// </summary>
public sealed record AdoError(
    [property: JsonPropertyName("$id")] string Id,
    object? InnerException,
    string Message,
    string TypeName,
    string TypeKey,
    int ErrorCode,
    int EventId)
{
    public static AdoError Create(string message, string typeKey) =>
        new("1", null, message, $"AdoPulse.MockAdo.{typeKey}, AdoPulse.MockAdo", typeKey, 0, 3000);
}
