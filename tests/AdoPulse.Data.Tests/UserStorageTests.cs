using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Data.Tests;

public sealed class UserStorageTests
{
    private static AppUser User(string username = "alice") => new()
    {
        Username = username,
        PasswordHash = "hash-value",
        Role = "Admin",
        Enabled = true,
        MustChangePassword = true,
        SecurityStamp = Guid.NewGuid(),
        Version = Guid.NewGuid(),
        CreatedAt = DateTimeOffset.UnixEpoch,
        UpdatedAt = DateTimeOffset.UnixEpoch,
    };

    [Fact]
    public async Task Users_round_trip_with_their_lockout_and_sign_in_state()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        var user = User();
        user.FailedSignInCount = 3;
        user.LockoutEnd = DateTimeOffset.UnixEpoch.AddMinutes(15);
        user.LastSignInAt = DateTimeOffset.UnixEpoch.AddHours(1);
        await using (var write = database.NewContext())
        {
            write.Users.Add(user);
            await write.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var read = database.NewContext();
        var stored = await read.Users.SingleAsync(TestContext.Current.CancellationToken);

        Assert.Equal("alice", stored.Username);
        Assert.Equal("Admin", stored.Role);
        Assert.True(stored.MustChangePassword);
        Assert.Equal(3, stored.FailedSignInCount);
        Assert.Equal(user.LockoutEnd, stored.LockoutEnd);
        Assert.Equal(user.LastSignInAt, stored.LastSignInAt);
        Assert.Equal(user.SecurityStamp, stored.SecurityStamp);
    }

    [Fact]
    public async Task Usernames_are_unique_regardless_of_case()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using var context = database.NewContext();
        context.Users.AddRange(User("alice"), User("ALICE"));

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Usernames_are_found_regardless_of_case()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using (var write = database.NewContext())
        {
            write.Users.Add(User("Alice"));
            await write.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var read = database.NewContext();

        Assert.NotNull(await read.Users.SingleOrDefaultAsync(user => user.Username == "aLiCe", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_stale_user_version_is_detected_on_save()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        var user = User();
        await using (var seed = database.NewContext())
        {
            seed.Users.Add(user);
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        await using var first = database.NewContext();
        await using var second = database.NewContext();
        var a = await first.Users.SingleAsync(TestContext.Current.CancellationToken);
        var b = await second.Users.SingleAsync(TestContext.Current.CancellationToken);
        a.Role = "Viewer";
        a.Version = Guid.NewGuid();
        await first.SaveChangesAsync(TestContext.Current.CancellationToken);

        b.Enabled = false;
        b.Version = Guid.NewGuid();

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync(TestContext.Current.CancellationToken));
    }
}
