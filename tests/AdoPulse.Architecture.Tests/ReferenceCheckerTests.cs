namespace AdoPulse.Architecture.Tests;

public sealed class ReferenceCheckerTests
{
    [Fact]
    public void Checker_reports_forbidden_reference_with_both_project_names()
    {
        var core = Project(DependencyRules.Core, references: DependencyRules.Data);

        var violations = ReferenceChecker.FindViolations([core], DependencyRules.AllowedSrcReferences);

        var violation = Assert.Single(violations);
        Assert.Equal("AdoPulse.Core must not reference AdoPulse.Data", violation);
    }

    [Fact]
    public void Checker_reports_mock_referencing_the_client()
    {
        var mock = Project(DependencyRules.MockAdo, references: DependencyRules.AzureDevOps);

        var violations = ReferenceChecker.FindViolations([mock], DependencyRules.AllowedSrcReferences);

        Assert.Equal(["AdoPulse.MockAdo must not reference AdoPulse.AzureDevOps"], violations);
    }

    [Fact]
    public void Checker_reports_project_without_a_dependency_rule()
    {
        var unknown = Project("AdoPulse.Unknown");

        var violations = ReferenceChecker.FindViolations([unknown], DependencyRules.AllowedSrcReferences);

        var violation = Assert.Single(violations);
        Assert.StartsWith("AdoPulse.Unknown has no dependency rule", violation, StringComparison.Ordinal);
    }

    [Fact]
    public void Checker_reports_nothing_for_allowed_references()
    {
        var api = Project(DependencyRules.Api, references: [DependencyRules.Core, DependencyRules.Collector]);

        var violations = ReferenceChecker.FindViolations([api], DependencyRules.AllowedSrcReferences);

        Assert.Empty(violations);
    }

    [Fact]
    public void Checker_reports_test_project_referencing_another_test_project()
    {
        var apiTests = Project("AdoPulse.Api.Tests", references: ["AdoPulse.Api", "AdoPulse.Core.Tests"]);
        var coreTests = Project("AdoPulse.Core.Tests", references: "AdoPulse.Core");

        var violations = ReferenceChecker.FindTestProjectReferences([apiTests, coreTests]);

        Assert.Equal(["AdoPulse.Api.Tests must not reference test project AdoPulse.Core.Tests"], violations);
    }

    private static ProjectFile Project(string name, params string[] references)
    {
        var items = string.Concat(references.Select(reference =>
            $"""<ProjectReference Include="..\{reference}\{reference}.csproj" />"""));

        return ProjectFile.Parse(name, $"""<Project Sdk="Microsoft.NET.Sdk"><ItemGroup>{items}</ItemGroup></Project>""");
    }
}
