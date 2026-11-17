using System.Globalization;
using System.Text.Json;

namespace AdoPulse.MockAdo.Tests.Contract;

/// <summary>
/// Checks JSON objects against the ADO 7.0 definitions in tests/fixtures/ado-7.0 (transcribed from
/// Microsoft Learn): every property must exist in the definition with the right JSON type and enum value.
/// The mock omits properties it has no value for, so a null is reported too.
/// </summary>
internal sealed class ContractChecker
{
    private readonly Dictionary<string, Dictionary<string, string>> _definitions = [];
    private readonly Dictionary<string, HashSet<string>> _enums = [];

    public ContractChecker()
    {
        var folder = Path.Combine(RepositoryRoot(), "tests/fixtures/ado-7.0");
        foreach (var file in Directory.EnumerateFiles(folder, "*.json"))
        {
            using var document = JsonDocument.Parse(File.ReadAllText(file));
            var root = document.RootElement;
            if (root.TryGetProperty("enums", out var enums))
            {
                foreach (var item in enums.EnumerateObject())
                {
                    _enums[item.Name] = [.. item.Value.EnumerateArray().Select(value => value.GetString()!)];
                }
                continue;
            }
            _definitions[root.GetProperty("definition").GetString()!] = root.GetProperty("properties")
                .EnumerateObject().ToDictionary(property => property.Name, property => property.Value.GetString()!);
        }
    }

    public IReadOnlyCollection<string> PropertiesOf(string definition) => _definitions[definition].Keys;

    public List<string> Check(JsonElement value, string definition, string path = "$")
    {
        var violations = new List<string>();
        if (value.ValueKind != JsonValueKind.Object)
        {
            violations.Add($"{path}: expected a {definition} object, got {value.ValueKind}");
            return violations;
        }

        var properties = _definitions[definition];
        foreach (var property in value.EnumerateObject())
        {
            var propertyPath = $"{path}.{property.Name}";
            if (!properties.TryGetValue(property.Name, out var type))
            {
                violations.Add($"{propertyPath}: not a property of {definition}");
                continue;
            }
            violations.AddRange(CheckType(property.Value, type, propertyPath));
        }
        return violations;
    }

    private List<string> CheckType(JsonElement value, string type, string path)
    {
        if (value.ValueKind == JsonValueKind.Null)
        {
            return [$"{path}: null (the mock omits properties without a value)"];
        }
        if (type.EndsWith("[]", StringComparison.Ordinal))
        {
            return value.ValueKind == JsonValueKind.Array
                ? [.. value.EnumerateArray().SelectMany((item, index) => CheckType(item, type[..^2], $"{path}[{index}]"))]
                : [$"{path}: expected an array of {type[..^2]}, got {value.ValueKind}"];
        }
        if (_definitions.ContainsKey(type))
        {
            return Check(value, type, path);
        }
        if (_enums.TryGetValue(type, out var allowed))
        {
            return value.ValueKind == JsonValueKind.String && allowed.Contains(value.GetString()!)
                ? []
                : [$"{path}: '{value}' is not a {type} value"];
        }

        var valid = type switch
        {
            "string" => value.ValueKind == JsonValueKind.String,
            "integer" => value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out _),
            "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
            "date-time" => value.ValueKind == JsonValueKind.String && IsUtcIsoDate(value.GetString()!),
            "uuid" => value.ValueKind == JsonValueKind.String && Guid.TryParseExact(value.GetString(), "D", out _),
            "object" => value.ValueKind == JsonValueKind.Object,
            "array" => value.ValueKind == JsonValueKind.Array,
            _ => throw new InvalidOperationException($"Unknown fixture type '{type}' at {path}."),
        };
        return valid ? [] : [$"{path}: '{value}' is not a valid {type}"];
    }

    private static bool IsUtcIsoDate(string text) =>
        text.EndsWith('Z')
        && DateTimeOffset.TryParseExact(text, ["yyyy-MM-dd'T'HH:mm:ssK", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK"],
            CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    internal static string RepositoryRoot() =>
        typeof(ContractChecker).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false)
            .Cast<System.Reflection.AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "RepositoryRoot").Value!;
}
