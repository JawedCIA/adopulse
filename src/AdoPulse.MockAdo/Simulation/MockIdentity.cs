using System.Globalization;

namespace AdoPulse.MockAdo.Simulation;

/// <summary>
/// The mock's people (F-050): user N is "Mock User NN", account MOCK\userNN, with an id derived from N, so a person
/// has the same identity in work item changes, builds, pull requests, and pushes, as on a real server.
/// </summary>
public static class MockIdentity
{
    public static Guid Id(int user) => new(user, 0, 0, [0x70, 0x72, 0, 0, 0, 0, 0, 0]);

    public static string DisplayName(int user) => string.Create(CultureInfo.InvariantCulture, $"Mock User {user:00}");

    public static string UniqueName(int user) => string.Create(CultureInfo.InvariantCulture, $"MOCK\\user{user:00}");

    /// <summary>The identity's url, as in the Learn samples: the collection's Identities route.</summary>
    public static string Url(string baseUrl, string collection, Guid id) =>
        $"{baseUrl}/{Uri.EscapeDataString(collection)}/_apis/Identities/{id}";
}
