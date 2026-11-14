using System.Text.Json.Nodes;
using AdoPulse.MockAdo.Simulation;

namespace AdoPulse.MockAdo.Tests.Simulation;

/// <summary>A small valid scenario as JSON, easy to break one field at a time.</summary>
internal static class TestScenarios
{
    public const string ValidJson = """
        {
          "name": "test",
          "seed": 42,
          "stepSeconds": 5,
          "collections": [
            {
              "name": "DefaultCollection",
              "projects": ["Platform", "Payments"],
              "pools": [
                { "name": "Windows", "agents": 4, "versions": ["3.248.0", "3.246.0"] },
                { "name": "Linux", "agents": 2, "versions": ["3.248.0"] }
              ],
              "definitionsPerProject": 3,
              "buildsPerHour": 10,
              "historicalBuilds": 0,
              "outcomes": { "succeeded": 0.8, "partiallySucceeded": 0.05, "failed": 0.12, "canceled": 0.03 },
              "agentOfflineChancePerHour": 0.02,
              "workItems": { "count": 100, "attachmentRate": 0.1 }
            }
          ],
          "chaos": { "latencyMs": [0, 50], "errorRate": 0, "rateLimitRate": 0, "dropRate": 0 }
        }
        """;

    public static ScenarioDefinition Valid(int? seed = null)
    {
        var json = JsonNode.Parse(ValidJson)!;
        if (seed is not null)
        {
            json["seed"] = seed.Value;
        }
        return ScenarioLoader.Parse(json.ToJsonString());
    }

    /// <summary>Returns the valid scenario JSON after applying <paramref name="change"/>.</summary>
    public static string With(Action<JsonNode> change)
    {
        var json = JsonNode.Parse(ValidJson)!;
        change(json);
        return json.ToJsonString();
    }
}
