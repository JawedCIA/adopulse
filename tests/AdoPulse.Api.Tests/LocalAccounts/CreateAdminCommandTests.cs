using AdoPulse.Api.Auth.LocalAccounts;
using AdoPulse.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;

namespace AdoPulse.Api.Tests.LocalAccounts;

[Trait("Category", "Integration")]
public sealed class CreateAdminCommandTests : IDisposable
{
    private const string Password = "sentinel-admin-passphrase-31";

    private readonly TestDatabaseFile _database = new();
    private readonly StringWriter _output = new();
    private readonly StringWriter _errors = new();

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        _database.Dispose();
        _output.Dispose();
        _errors.Dispose();
    }

    private Task<int> RunAsync(string? stdin, params string[] args) =>
        CreateAdminCommand.RunAsync(
            ["--Database:Provider=Sqlite", $"--ConnectionStrings:AdoPulse={_database.ConnectionString}", .. args],
            new StringReader(stdin ?? ""), _output, _errors, TestContext.Current.CancellationToken);

    private string Everything => _output + "\n" + _errors;

    private List<(string Username, string Role, bool Enabled, bool MustChange, string Hash)> Users()
    {
        using var connection = new SqliteConnection(_database.ConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Username, Role, Enabled, MustChangePassword, PasswordHash FROM Users";
        using var reader = command.ExecuteReader();
        var users = new List<(string, string, bool, bool, string)>();
        while (reader.Read())
        {
            users.Add((reader.GetString(0), reader.GetString(1), reader.GetBoolean(2), reader.GetBoolean(3), reader.GetString(4)));
        }
        return users;
    }

    private List<(string Actor, string Action)> Audit()
    {
        using var connection = new SqliteConnection(_database.ConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Actor, Action FROM AuditEntries ORDER BY Id";
        using var reader = command.ExecuteReader();
        var entries = new List<(string, string)>();
        while (reader.Read())
        {
            entries.Add((reader.GetString(0), reader.GetString(1)));
        }
        return entries;
    }

    [Fact]
    public async Task Creates_an_enabled_admin_from_the_password_on_standard_input()
    {
        Assert.Equal(0, await ApiFactory.MigrateAsync(_database));

        var exit = await RunAsync(Password + "\n", "--username", "root");

        Assert.Equal(0, exit);
        var user = Assert.Single(Users());
        Assert.Equal(("root", "Admin", true, false), (user.Username, user.Role, user.Enabled, user.MustChange));
        var probe = new AppUser { Username = "root", PasswordHash = user.Hash, Role = "Admin" };
        Assert.NotEqual(PasswordVerificationResult.Failed, new PasswordHasher<AppUser>().VerifyHashedPassword(probe, user.Hash, Password));
        Assert.Equal([("command-line", "user.created")], Audit());
        Assert.Contains("Created Admin 'root'", _output.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(Password, Everything, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_generated_password_is_printed_once_and_must_be_changed_at_first_sign_in()
    {
        Assert.Equal(0, await ApiFactory.MigrateAsync(_database));

        var exit = await RunAsync(null, "--username", "demo-admin", "--generate-password");

        Assert.Equal(0, exit);
        var user = Assert.Single(Users());
        Assert.Equal(("demo-admin", "Admin", true, true), (user.Username, user.Role, user.Enabled, user.MustChange));
        var line = Assert.Single(_output.ToString().Split('\n'), text => text.StartsWith("Password (shown once): ", StringComparison.Ordinal));
        var password = line["Password (shown once): ".Length..].Trim();
        Assert.True(password.Length >= 20, password.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var probe = new AppUser { Username = "demo-admin", PasswordHash = user.Hash, Role = "Admin" };
        Assert.NotEqual(PasswordVerificationResult.Failed, new PasswordHasher<AppUser>().VerifyHashedPassword(probe, user.Hash, password));
        Assert.Equal(2, Everything.Split(password).Length);
    }

    [Fact]
    public async Task With_if_missing_an_existing_account_is_left_unchanged_and_no_password_is_printed()
    {
        Assert.Equal(0, await ApiFactory.MigrateAsync(_database));
        Assert.Equal(0, await RunAsync(Password, "--username", "demo-admin"));
        var before = Assert.Single(Users()).Hash;

        var exit = await RunAsync(null, "--username", "Demo-Admin", "--generate-password", "--if-missing");

        Assert.Equal(0, exit);
        Assert.Equal(before, Assert.Single(Users()).Hash);
        Assert.Contains("already exists", _output.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("Password", _output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Works_whatever_the_auth_mode_is()
    {
        Assert.Equal(0, await ApiFactory.MigrateAsync(_database));

        var exit = await RunAsync(Password, "--username", "root", "--Auth:Mode=Negotiate");

        Assert.Equal(0, exit);
        Assert.Single(Users());
    }

    [Fact]
    public async Task Refuses_an_existing_username_regardless_of_case()
    {
        Assert.Equal(0, await ApiFactory.MigrateAsync(_database));
        Assert.Equal(0, await RunAsync(Password, "--username", "root"));

        var exit = await RunAsync(Password, "--username", "ROOT");

        Assert.Equal(1, exit);
        Assert.Single(Users());
        Assert.Contains("already has this username", _errors.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Refuses_a_weak_password_without_echoing_it()
    {
        Assert.Equal(0, await ApiFactory.MigrateAsync(_database));

        var exit = await RunAsync("root-is-short", "--username", "root");

        Assert.Equal(1, exit);
        Assert.Empty(Users());
        Assert.Contains("username", _errors.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("root-is-short", Everything, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Refuses_a_password_given_as_an_argument()
    {
        Assert.Equal(0, await ApiFactory.MigrateAsync(_database));

        var exit = await RunAsync(Password, "--username", "root", "--password", Password);

        Assert.Equal(1, exit);
        Assert.Empty(Users());
        Assert.Contains("standard input", _errors.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(Password, Everything, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task Needs_a_password_on_standard_input(string? stdin)
    {
        Assert.Equal(0, await ApiFactory.MigrateAsync(_database));

        var exit = await RunAsync(stdin, "--username", "root");

        Assert.Equal(1, exit);
        Assert.Empty(Users());
    }

    [Fact]
    public async Task Needs_a_username()
    {
        Assert.Equal(0, await ApiFactory.MigrateAsync(_database));

        var exit = await RunAsync(Password);

        Assert.Equal(1, exit);
        Assert.Contains("--username", _errors.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Points_to_the_migrate_command_when_the_database_is_not_migrated()
    {
        var exit = await RunAsync(Password, "--username", "root");

        Assert.Equal(1, exit);
        Assert.Contains("migrate", _errors.ToString(), StringComparison.Ordinal);
    }
}
