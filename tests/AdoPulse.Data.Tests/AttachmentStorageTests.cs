using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AdoPulse.Data.Tests;

/// <summary>F-041: attachments, the attachments scan, and attachment retention.</summary>
public sealed class AttachmentStorageTests
{
    private static readonly Guid _profile = Guid.Parse("4f7d2c1a-0000-0000-0000-000000000041");
    private static readonly DateTimeOffset _now = new(2026, 11, 20, 9, 0, 0, TimeSpan.Zero);

    private static AttachmentRecord Attachment(string key, DateTimeOffset attached, string collection = "DefaultCollection") => new()
    {
        ProfileId = _profile,
        Collection = collection,
        AttachmentKey = key,
        WorkItemId = 42,
        Project = "Platform",
        Type = "Test Case",
        IsTestCase = true,
        Title = "Login works",
        FileName = "results.trx",
        Size = 2048,
        AttachedDate = attached,
    };

    [Fact]
    public async Task Attachments_and_scans_round_trip()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using (var write = database.NewContext())
        {
            write.AttachmentRecords.Add(Attachment("a1", _now));
            write.AttachmentScans.Add(new AttachmentScan
            {
                ProfileId = _profile,
                Collection = "DefaultCollection",
                Project = "Platform",
                ChangedSince = _now.AddDays(-30),
                ReadAt = _now,
            });
            await write.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var read = database.NewContext();
        var stored = await read.AttachmentRecords.SingleAsync(TestContext.Current.CancellationToken);
        var scan = await read.AttachmentScans.SingleAsync(TestContext.Current.CancellationToken);

        Assert.Equal(("a1", 42, true, "results.trx", 2048L, _now), (stored.AttachmentKey, stored.WorkItemId, stored.IsTestCase, stored.FileName, stored.Size, stored.AttachedDate));
        Assert.Equal((_now.AddDays(-30), (DateTimeOffset?)_now), (scan.ChangedSince, scan.ReadAt));
    }

    [Fact]
    public async Task The_real_type_and_a_name_mismatch_are_unset_until_the_content_is_inspected()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using (var write = database.NewContext())
        {
            var inspected = Attachment("a1", _now);
            inspected.FileName = "repro-steps.txt";
            inspected.RealType = "windowsExecutable";
            inspected.NameMismatch = true;
            write.AttachmentRecords.AddRange(inspected, Attachment("a2", _now));
            await write.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var read = database.NewContext();
        var stored = await read.AttachmentRecords.OrderBy(attachment => attachment.AttachmentKey).ToListAsync(TestContext.Current.CancellationToken);

        Assert.Equal(("windowsExecutable", true), (stored[0].RealType, stored[0].NameMismatch));
        Assert.Equal(((string?)null, false), (stored[1].RealType, stored[1].NameMismatch));
    }

    [Fact]
    public async Task An_attachment_is_stored_once_per_collection()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using var context = database.NewContext();
        context.AttachmentRecords.AddRange(Attachment("a1", _now), Attachment("a1", _now));

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(TestContext.Current.CancellationToken));

        await using var other = database.NewContext();
        other.AttachmentRecords.AddRange(Attachment("a1", _now), Attachment("a1", _now, collection: "Second"));
        await other.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Retention_removes_attachments_older_than_their_window_which_defaults_to_90_days()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using (var seed = database.NewContext())
        {
            seed.AttachmentRecords.AddRange(Attachment("old", _now.AddDays(-25)), Attachment("new", _now.AddDays(-15)));
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        await using var context = database.NewContext();
        var service = new RetentionService(context, new FakeClock(_now), Options.Create(new DatabaseOptions
        {
            Provider = "Sqlite",
            ConnectionString = "Data Source=:memory:",
            Retention = { AttachmentDays = 20 },
        }));

        var result = await service.PurgeAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, result.AttachmentsDeleted);
        Assert.Equal("new", (await context.AttachmentRecords.SingleAsync(TestContext.Current.CancellationToken)).AttachmentKey);
        Assert.Equal(90, new RetentionOptions().AttachmentDays);
        var options = new DatabaseOptions { Provider = "Sqlite", ConnectionString = "Data Source=:memory:" };
        options.Retention.AttachmentDays = 0;
        Assert.Contains(options.Validate(), error => error.Contains("Database:Retention:AttachmentDays", StringComparison.Ordinal));
    }
}
