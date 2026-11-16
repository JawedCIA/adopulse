using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Data.Tests;

public sealed class ConnectionStorageTests
{
    private static ConnectionProfile Profile(string name = "Mock ADO") => new()
    {
        Name = name,
        Kind = "Server",
        BaseUrl = "https://ado.example.local",
        Collections = ["DefaultCollection", "Second"],
        ApiVersion = "7.0",
        AuthMode = "Pat",
        ProtectedSecret = "protected-value",
        Version = Guid.NewGuid(),
        CreatedAt = DateTimeOffset.UnixEpoch,
        UpdatedAt = DateTimeOffset.UnixEpoch,
    };

    [Fact]
    public async Task Profiles_round_trip_with_their_collections_and_capabilities()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        var profile = Profile();
        profile.Capabilities = ["build", "distributedTask"];
        await using (var write = database.NewContext())
        {
            write.ConnectionProfiles.Add(profile);
            await write.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var read = database.NewContext();
        var stored = await read.ConnectionProfiles.SingleAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["DefaultCollection", "Second"], stored.Collections);
        Assert.Equal(["build", "distributedTask"], stored.Capabilities);
        Assert.Equal(profile.Version, stored.Version);
    }

    [Fact]
    public async Task The_windows_username_and_the_probe_result_round_trip()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        var profile = Profile();
        profile.AuthMode = "WindowsCredentials";
        profile.Username = @"CONTOSO\svc-adopulse";
        profile.ProbedAt = DateTimeOffset.UnixEpoch.AddHours(2);
        profile.ProbeSummary = "Signed in. 1 of 2 areas available.";
        profile.ProbeAreas = [new ProbeArea { Area = "core", Status = "available" }, new ProbeArea { Area = "distributedTask", Status = "notPermitted" }];
        await using (var write = database.NewContext())
        {
            write.ConnectionProfiles.Add(profile);
            await write.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var read = database.NewContext();
        var stored = await read.ConnectionProfiles.SingleAsync(TestContext.Current.CancellationToken);

        Assert.Equal(@"CONTOSO\svc-adopulse", stored.Username);
        Assert.Equal(profile.ProbedAt, stored.ProbedAt);
        Assert.Equal("Signed in. 1 of 2 areas available.", stored.ProbeSummary);
        Assert.Equal(
            [("core", "available"), ("distributedTask", "notPermitted")],
            stored.ProbeAreas.Select(area => (area.Area, area.Status)));
    }

    [Fact]
    public async Task A_profile_saved_before_the_probe_existed_loads_with_no_probe_areas()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using (var write = database.NewContext())
        {
            write.ConnectionProfiles.Add(Profile());
            await write.SaveChangesAsync(TestContext.Current.CancellationToken);
            // Rows from before the ConnectionAuthAndProbe migration have no value in the new column.
            await write.Database.ExecuteSqlAsync($"UPDATE ConnectionProfiles SET ProbeAreas = NULL", TestContext.Current.CancellationToken);
        }

        await using var read = database.NewContext();
        var stored = await read.ConnectionProfiles.SingleAsync(TestContext.Current.CancellationToken);

        Assert.NotNull(stored.ProbeAreas);
        Assert.Empty(stored.ProbeAreas);
        Assert.Null(stored.ProbedAt);
    }

    [Fact]
    public async Task Names_are_unique_regardless_of_case()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using var context = database.NewContext();
        context.ConnectionProfiles.AddRange(Profile("Mock ADO"), Profile("MOCK ado"));

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_stale_version_is_detected_on_save()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        var profile = Profile();
        await using (var seed = database.NewContext())
        {
            seed.ConnectionProfiles.Add(profile);
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        await using var first = database.NewContext();
        await using var second = database.NewContext();
        var a = await first.ConnectionProfiles.SingleAsync(TestContext.Current.CancellationToken);
        var b = await second.ConnectionProfiles.SingleAsync(TestContext.Current.CancellationToken);

        a.BaseUrl = "https://a.example.local";
        a.Version = Guid.NewGuid();
        await first.SaveChangesAsync(TestContext.Current.CancellationToken);
        b.BaseUrl = "https://b.example.local";
        b.Version = Guid.NewGuid();

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Audit_entries_can_be_added_but_never_changed_or_deleted()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using var context = database.NewContext();
        var entry = new AuditEntry { At = DateTimeOffset.UnixEpoch, Actor = "alice", Action = "connection.created", TargetType = "connection" };
        context.AuditEntries.Add(entry);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);

        entry.Actor = "mallory";
        var change = await Record.ExceptionAsync(() => context.SaveChangesAsync(TestContext.Current.CancellationToken));
        context.ChangeTracker.Clear();
        context.AuditEntries.Remove(await context.AuditEntries.SingleAsync(TestContext.Current.CancellationToken));
        var delete = await Record.ExceptionAsync(() => context.SaveChangesAsync(TestContext.Current.CancellationToken));

        Assert.IsType<InvalidOperationException>(change);
        Assert.IsType<InvalidOperationException>(delete);
        context.ChangeTracker.Clear();
        Assert.Equal("alice", (await context.AuditEntries.SingleAsync(TestContext.Current.CancellationToken)).Actor);
    }
}
