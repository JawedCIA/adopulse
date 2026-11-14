namespace AdoPulse.Data;

/// <summary>
/// Supported database providers. SQL Server is deferred: its driver brings in Microsoft-licensed
/// native packages that need a licensing review first (docs/adr/0005-sqlite-only-for-now.md).
/// </summary>
public enum DatabaseProvider
{
    Sqlite,
}
