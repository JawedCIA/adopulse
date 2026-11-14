namespace AdoPulse.Data.Tests;

public sealed class DatabaseOptionsTests
{
    private static DatabaseOptions Valid() => new() { Provider = "Sqlite", ConnectionString = "Data Source=test.db" };

    [Theory]
    [InlineData("Sqlite", DatabaseProvider.Sqlite)]
    [InlineData("sqlite", DatabaseProvider.Sqlite)]
    public void Accepts_sqlite(string provider, DatabaseProvider expected)
    {
        var options = Valid();
        options.Provider = provider;

        Assert.Empty(options.Validate());
        Assert.Equal(expected, options.ParsedProvider);
    }

    [Theory]
    [InlineData(null, "Database:Provider is required")]
    [InlineData("", "Database:Provider is required")]
    [InlineData("Oracle", "Database:Provider must be Sqlite")]
    [InlineData("0", "Database:Provider must be Sqlite")]
    public void Rejects_a_missing_or_unknown_provider(string? provider, string message)
    {
        var options = Valid();
        options.Provider = provider;

        Assert.Contains(options.Validate(), error => error.StartsWith(message, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("SqlServer")]
    [InlineData("sqlserver")]
    public void Rejects_sql_server_until_its_licensing_review_with_a_pointer_to_the_adr(string provider)
    {
        var options = Valid();
        options.Provider = provider;

        var error = Assert.Single(options.Validate());

        Assert.Contains("SqlServer is not available yet", error, StringComparison.Ordinal);
        Assert.Contains("docs/adr/0005", error, StringComparison.Ordinal);
    }

    [Fact]
    public void Requires_a_connection_string_and_never_echoes_it()
    {
        var options = Valid();
        options.ConnectionString = "   ";

        var error = Assert.Single(options.Validate());

        Assert.StartsWith("ConnectionStrings:AdoPulse is required", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, 30, 1000)]
    [InlineData(90, -1, 1000)]
    [InlineData(90, 30, 0)]
    public void Rejects_non_positive_retention_settings(int agentDays, int runDays, int batchSize)
    {
        var options = Valid();
        options.Retention.AgentSnapshotDays = agentDays;
        options.Retention.CollectorRunDays = runDays;
        options.Retention.BatchSize = batchSize;

        Assert.Contains(options.Validate(), error => error.StartsWith("Database:Retention:", StringComparison.Ordinal));
    }

    [Fact]
    public void Retention_defaults_are_90_and_30_days()
    {
        var retention = new RetentionOptions();

        Assert.Equal(90, retention.AgentSnapshotDays);
        Assert.Equal(30, retention.CollectorRunDays);
    }
}
