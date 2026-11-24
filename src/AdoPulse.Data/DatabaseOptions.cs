namespace AdoPulse.Data;

/// <summary>
/// Database settings (section Database, plus ConnectionStrings:AdoPulse and ConnectionStrings:AdoPulseMigrations).
/// Connection strings come only from configuration and are never echoed in validation messages.
/// </summary>
public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    /// <summary>"Sqlite". (SQL Server is deferred; see docs/adr/0005-sqlite-only-for-now.md.)</summary>
    public string? Provider { get; set; }

    /// <summary>Runtime connection (ConnectionStrings:AdoPulse).</summary>
    public string? ConnectionString { get; set; }

    /// <summary>Optional connection for the migrate command, so a separate identity can own schema changes.</summary>
    public string? MigrationsConnectionString { get; set; }

    /// <summary>Apply pending migrations when the app starts. Off by default; use the migrate command instead.</summary>
    public bool MigrateOnStartup { get; set; }

    public RetentionOptions Retention { get; set; } = new();

    public DatabaseProvider ParsedProvider =>
        Enum.TryParse<DatabaseProvider>(Provider, ignoreCase: true, out var provider) && Enum.IsDefined(provider)
            ? provider
            : throw new InvalidOperationException("Database:Provider is not valid. Call Validate() first.");

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(Provider))
        {
            errors.Add("Database:Provider is required. Set it to Sqlite.");
        }
        else if (Provider.Equals("SqlServer", StringComparison.OrdinalIgnoreCase))
        {
            errors.Add("Database:Provider SqlServer is not available yet: its driver needs a licensing review first. Use Sqlite (see docs/adr/0005-sqlite-only-for-now.md).");
        }
        else if (!Enum.TryParse<DatabaseProvider>(Provider, ignoreCase: true, out var provider) || !Enum.IsDefined(provider)
            || int.TryParse(Provider, out _))
        {
            errors.Add($"Database:Provider must be Sqlite, not '{Provider}'.");
        }

        if (string.IsNullOrWhiteSpace(ConnectionString))
        {
            errors.Add("ConnectionStrings:AdoPulse is required. Set it through configuration, for example the ConnectionStrings__AdoPulse environment variable.");
        }

        if (Retention.AgentSnapshotDays < 1)
        {
            errors.Add("Database:Retention:AgentSnapshotDays must be at least 1.");
        }
        if (Retention.CollectorRunDays < 1)
        {
            errors.Add("Database:Retention:CollectorRunDays must be at least 1.");
        }
        if (Retention.QueueSnapshotDays < 1)
        {
            errors.Add("Database:Retention:QueueSnapshotDays must be at least 1.");
        }
        if (Retention.JobWaitDays < 1)
        {
            errors.Add("Database:Retention:JobWaitDays must be at least 1.");
        }
        if (Retention.CompletedBuildDays < 1)
        {
            errors.Add("Database:Retention:CompletedBuildDays must be at least 1.");
        }
        if (Retention.AttachmentDays < 1)
        {
            errors.Add("Database:Retention:AttachmentDays must be at least 1.");
        }
        if (Retention.ActivityDays < 1)
        {
            errors.Add("Database:Retention:ActivityDays must be at least 1.");
        }
        if (Retention.AlertDays < 1)
        {
            errors.Add("Database:Retention:AlertDays must be at least 1.");
        }
        if (Retention.DeploymentDays < 1)
        {
            errors.Add("Database:Retention:DeploymentDays must be at least 1.");
        }
        if (Retention.PlatformDays < 1)
        {
            errors.Add("Database:Retention:PlatformDays must be at least 1.");
        }
        if (Retention.PullRequestDays < 1)
        {
            errors.Add("Database:Retention:PullRequestDays must be at least 1.");
        }
        if (Retention.TestRunDays < 1)
        {
            errors.Add("Database:Retention:TestRunDays must be at least 1.");
        }
        if (Retention.RunningBuildDays < 1)
        {
            errors.Add("Database:Retention:RunningBuildDays must be at least 1.");
        }
        if (Retention.BatchSize < 1)
        {
            errors.Add("Database:Retention:BatchSize must be at least 1.");
        }
        return errors;
    }
}
