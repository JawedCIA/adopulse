using System.Text.Json;
using System.Text.Json.Serialization;

namespace AdoPulse.AzureDevOps.Dtos;

/// <summary>What an identity is (F-052), told apart from Read Identities' own fields.</summary>
public enum IdentityKind
{
    /// <summary>A person (not a container).</summary>
    User,

    /// <summary>A group Azure DevOps keeps itself: its descriptor's type is Microsoft.TeamFoundation.Identity.</summary>
    AzureDevOpsGroup,

    /// <summary>Any other container, which on a server joined to a domain is an AD group (Learn shows no AD sample).</summary>
    AdGroup,
}

/// <summary>
/// Identity (ims/identities/read-identities, api-version 7.0), the fields the Access page reads (F-052). The Learn
/// samples send <c>descriptor</c>, <c>members</c>, and <c>memberOf</c> as strings ("type;identifier"); the definition
/// types them as IdentityDescriptor objects, so both are read.
/// </summary>
public sealed class Identity
{
    public const string TeamFoundationType = "Microsoft.TeamFoundation.Identity";

    public Guid Id { get; init; }

    [JsonConverter(typeof(DescriptorConverter))]
    public string? Descriptor { get; init; }

    /// <summary>For a group, its scope and name, for example [Platform]\Contributors; for a person, their name.</summary>
    public string? ProviderDisplayName { get; init; }

    public bool IsContainer { get; init; }

    public bool IsActive { get; init; }

    [JsonConverter(typeof(DescriptorListConverter))]
    public IReadOnlyList<string> Members { get; init; } = [];

    [JsonConverter(typeof(DescriptorListConverter))]
    public IReadOnlyList<string> MemberOf { get; init; } = [];

    /// <summary>The property bag: each value an object with $type and $value, as in the samples.</summary>
    public IReadOnlyDictionary<string, JsonElement>? Properties { get; init; }

    public IdentityKind Kind =>
        !IsContainer ? IdentityKind.User
        : Descriptor?.StartsWith(TeamFoundationType + ";", StringComparison.OrdinalIgnoreCase) == true ? IdentityKind.AzureDevOpsGroup
        : IdentityKind.AdGroup;

    /// <summary>A property's value as text (for example Account, Domain, ScopeName), or null.</summary>
    public string? Property(string name) =>
        Properties is not null && Properties.TryGetValue(name, out var value) && value.ValueKind == JsonValueKind.Object
            && value.TryGetProperty("$value", out var text) && text.ValueKind == JsonValueKind.String
            ? text.GetString()
            : null;

    /// <summary>The account as people know it: DOMAIN\account for a person or an AD group, the group's full name otherwise.</summary>
    public string AccountName =>
        Kind == IdentityKind.AzureDevOpsGroup || string.IsNullOrEmpty(Property("Account"))
            ? ProviderDisplayName ?? ""
            : string.IsNullOrEmpty(Property("Domain")) ? Property("Account")! : $"{Property("Domain")}\\{Property("Account")}";
}

/// <summary>WebApiTeam (core/teams/get-teams, api-version 7.0): a team of a project.</summary>
public sealed class WebApiTeam
{
    public Guid Id { get; init; }

    public string? Name { get; init; }

    public string? Description { get; init; }
}

/// <summary>TeamMember (core/teams/get-team-members-with-extended-properties, api-version 7.0).</summary>
public sealed class TeamMember
{
    public IdentityRef? Identity { get; init; }

    public bool IsTeamAdmin { get; init; }
}

/// <summary>Reads a descriptor sent as "type;identifier" or as { identityType, identifier }.</summary>
public sealed class DescriptorConverter : JsonConverter<string?>
{
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => ReadOne(ref reader);

    public override void Write(Utf8JsonWriter writer, string? value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value);
    }

    internal static string? ReadOne(ref Utf8JsonReader reader)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.String:
                return reader.GetString();
            case JsonTokenType.StartObject:
                using (var document = JsonDocument.ParseValue(ref reader))
                {
                    var root = document.RootElement;
                    var type = root.TryGetProperty("identityType", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
                    var identifier = root.TryGetProperty("identifier", out var i) && i.ValueKind == JsonValueKind.String ? i.GetString() : null;
                    return type is null || identifier is null ? null : $"{type};{identifier}";
                }
            default:
                reader.Skip();
                return null;
        }
    }
}

/// <summary>Reads a list of descriptors, each a string or an object.</summary>
public sealed class DescriptorListConverter : JsonConverter<IReadOnlyList<string>>
{
    public override IReadOnlyList<string> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            reader.Skip();
            return [];
        }
        var list = new List<string>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (DescriptorConverter.ReadOne(ref reader) is { } descriptor)
            {
                list.Add(descriptor);
            }
        }
        return list;
    }

    public override void Write(Utf8JsonWriter writer, IReadOnlyList<string> value, JsonSerializerOptions options) =>
        JsonSerializer.Serialize(writer, value, options);
}
