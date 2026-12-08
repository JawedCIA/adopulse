using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace AdoPulse.Api.Database;

/// <summary>
/// <c>AdoPulse.Api migrate</c>: applies pending migrations one at a time, saying which and how long each took, with a
/// line every 30 seconds through a long one (F-095). Exit codes: 0 done, 1 failed, 2 stopped at a lock a previous
/// run left behind. <c>migrate --release-lock</c> removes that lock and changes nothing else.
/// Uses ConnectionStrings:AdoPulseMigrations when set, so a separate identity can own schema changes.
/// Never prints a connection string or a path.
/// </summary>
public static class MigrateCommand
{
    public const string Name = "migrate";

    public const string ReleaseLockOption = "--release-lock";

    public const int Succeeded = 0;
    public const int Failed = 1;
    public const int LockHeld = 2;

    public static async Task<int> RunAsync(
        string[] args, TextWriter output, TextWriter errors, CancellationToken cancellationToken, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(errors);
        time ??= TimeProvider.System;
        // The heartbeat writes from a timer thread.
        output = TextWriter.Synchronized(output);

        var releaseLock = args.Contains(ReleaseLockOption, StringComparer.OrdinalIgnoreCase);
        var configuration = CommandLineConfiguration.Build([.. args.Where(arg => !arg.Equals(ReleaseLockOption, StringComparison.OrdinalIgnoreCase))]);

        var options = new DatabaseOptions();
        configuration.GetSection(DatabaseOptions.SectionName).Bind(options);
        options.ConnectionString ??= configuration.GetConnectionString("AdoPulse");
        options.MigrationsConnectionString ??= configuration.GetConnectionString("AdoPulseMigrations");

        var problems = options.Validate();
        if (problems.Count > 0)
        {
            foreach (var problem in problems)
            {
                await errors.WriteLineAsync(problem);
            }
            return Failed;
        }

        try
        {
            await using var db = AdoPulseDbContextFactory.Create(options, forMigrations: true);
            if (releaseLock)
            {
                var released = await MigrationLock.ReleaseAsync(db.Database, cancellationToken);
                await output.WriteLineAsync(released is null ? MigrationMessages.NoLock : MigrationMessages.Released(released));
                return Succeeded;
            }

            // EF Core would wait for a leftover lock forever, silently: stop and explain instead.
            if (await MigrationLock.FindAsync(db.Database, cancellationToken) is { } held)
            {
                await errors.WriteLineAsync(MigrationMessages.LockHeld(held, time.GetUtcNow()));
                return LockHeld;
            }

            return await ApplyAsync(db, output, time, cancellationToken);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            // A known cause in plain words; otherwise the type only: provider messages can include server and database names.
            await errors.WriteLineAsync(DatabaseFailure.Describe(error)
                ?? $"Migration failed ({error.GetType().Name}). Check the connection settings and that the server is reachable.");
            return Failed;
        }
    }

    private static async Task<int> ApplyAsync(AdoPulseDbContext db, TextWriter output, TimeProvider time, CancellationToken cancellationToken)
    {
        var pending = (await db.Database.GetPendingMigrationsAsync(cancellationToken)).ToList();
        if (pending.Count == 0)
        {
            await output.WriteLineAsync("The database is up to date. Applied 0 migrations.");
            return Succeeded;
        }

        var names = pending.Select(MigrationMessages.NameOf).ToList();
        await output.WriteLineAsync($"{pending.Count} to apply: {string.Join(", ", names)}.");

        var migrator = db.GetService<IMigrator>();
        var started = time.GetUtcNow();
        for (var index = 0; index < pending.Count; index++)
        {
            await output.WriteLineAsync($"Applying {index + 1} of {pending.Count}: {names[index]}…");
            var stepStarted = time.GetUtcNow();
            using (new StepHeartbeat(time, output, names[index]))
            {
                await migrator.MigrateAsync(pending[index], cancellationToken);
            }
            await output.WriteLineAsync($"  done in {MigrationMessages.Duration(time.GetUtcNow() - stepStarted)}.");
        }

        await output.WriteLineAsync(
            $"Applied {pending.Count} migration(s) in {MigrationMessages.Duration(time.GetUtcNow() - started)}: {string.Join(", ", names)}.");
        return Succeeded;
    }
}
