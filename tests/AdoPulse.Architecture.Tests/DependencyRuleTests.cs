namespace AdoPulse.Architecture.Tests;

public sealed class DependencyRuleTests
{
    public static TheoryData<string> SrcProjectNames => new(DependencyRules.AllowedSrcReferences.Keys);

    [Theory]
    [MemberData(nameof(SrcProjectNames))]
    public void Src_projects_reference_only_allowed_projects(string projectName)
    {
        var project = Repository.SrcProjects().SingleOrDefault(candidate => candidate.Name == projectName);
        Assert.NotNull(project);

        var violations = ReferenceChecker.FindViolations([project], DependencyRules.AllowedSrcReferences);

        Assert.Empty(violations);
    }

    [Fact]
    public void Every_src_project_has_a_dependency_rule()
    {
        var violations = ReferenceChecker.FindViolations(Repository.SrcProjects(), DependencyRules.AllowedSrcReferences);

        Assert.Empty(violations);
    }

    [Fact]
    public void MockAdo_references_nothing_in_src()
    {
        var mock = Repository.SrcProjects().Single(project => project.Name == DependencyRules.MockAdo);

        Assert.Empty(mock.ProjectReferences);
    }

    [Fact]
    public void Test_projects_never_reference_test_projects()
    {
        var violations = ReferenceChecker.FindTestProjectReferences(Repository.TestProjects());

        Assert.Empty(violations);
    }
}
