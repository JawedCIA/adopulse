namespace AdoPulse.MockAdo.Tests;

/// <summary>The mock with no PAT configured, which must refuse to start.</summary>
public sealed class MockAdoFactoryWithoutPat : MockAdoFactory
{
    protected override string? Pat => null;
}
