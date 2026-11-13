namespace AdoPulse.Architecture.Tests;

/// <summary>Finds project references that break the dependency rules.</summary>
internal static class ReferenceChecker
{
    public static IReadOnlyList<string> FindViolations(
        IEnumerable<ProjectFile> projects,
        IReadOnlyDictionary<string, IReadOnlySet<string>> allowedReferences)
    {
        var violations = new List<string>();
        foreach (var project in projects)
        {
            if (!allowedReferences.TryGetValue(project.Name, out var allowed))
            {
                violations.Add(
                    $"{project.Name} has no dependency rule. Add it to docs/ARCHITECTURE.md and DependencyRules.");
                continue;
            }

            violations.AddRange(project.ProjectReferences
                .Where(reference => !allowed.Contains(reference))
                .Select(reference => $"{project.Name} must not reference {reference}"));
        }

        return violations;
    }

    public static IReadOnlyList<string> FindTestProjectReferences(IReadOnlyCollection<ProjectFile> testProjects)
    {
        var testProjectNames = testProjects.Select(project => project.Name).ToHashSet(StringComparer.Ordinal);

        return testProjects
            .SelectMany(project => project.ProjectReferences
                .Where(testProjectNames.Contains)
                .Select(reference => $"{project.Name} must not reference test project {reference}"))
            .ToList();
    }
}
