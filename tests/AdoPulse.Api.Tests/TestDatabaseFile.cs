using Microsoft.Data.Sqlite;

namespace AdoPulse.Api.Tests;

/// <summary>A SQLite file in a fresh temporary folder, deleted after the test.</summary>
public sealed class TestDatabaseFile : IDisposable
{
    private readonly string _folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "adopulse-tests", Guid.NewGuid().ToString("N"));

    public TestDatabaseFile()
    {
        Directory.CreateDirectory(_folder);
    }

    public string Folder => _folder;

    public string Path => System.IO.Path.Combine(_folder, "adopulse.db");

    public string ConnectionString => $"Data Source={Path}";

    /// <summary>Names of the tables in the file (empty if the file does not exist).</summary>
    public List<string> Tables()
    {
        if (!File.Exists(Path))
        {
            return [];
        }
        using var connection = new SqliteConnection($"{ConnectionString};Mode=ReadOnly");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' ORDER BY name";
        using var reader = command.ExecuteReader();
        var tables = new List<string>();
        while (reader.Read())
        {
            tables.Add(reader.GetString(0));
        }
        return tables;
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // A locked file on some platforms; the OS temp cleanup removes it later.
        }
    }
}
