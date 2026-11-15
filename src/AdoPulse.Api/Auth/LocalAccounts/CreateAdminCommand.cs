using AdoPulse.Api.Audit;
using AdoPulse.Api.Database;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AdoPulse.Api.Auth.LocalAccounts;

/// <summary>
/// <c>AdoPulse.Api create-admin --username &lt;name&gt;</c>: creates an enabled local Admin (0 on success,
/// 1 on any error). The password is read from standard input only, never from an argument or an
/// environment variable, so it stays out of shell history and process listings. Works in any
/// Auth:Mode, so the first Admin can exist before LocalAccounts is switched on.
/// </summary>
public static class CreateAdminCommand
{
    public const string Name = "create-admin";

    public const string Actor = "command-line";

    public static async Task<int> RunAsync(
        string[] args, TextReader input, TextWriter output, TextWriter errors, CancellationToken cancellationToken,
        bool interactive = false)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(errors);

        // The command's own arguments are read here, not through configuration, so an environment
        // variable such as USERNAME can never fill them in.
        string? username = null;
        var rest = new List<string>();
        for (var index = 0; index < args.Length; index++)
        {
            var arg = args[index];
            if (arg.StartsWith("--password", StringComparison.OrdinalIgnoreCase))
            {
                await errors.WriteLineAsync("Do not pass the password as an argument. Type it when asked, or pipe it to standard input.");
                return 1;
            }
            if (arg.StartsWith("--username=", StringComparison.OrdinalIgnoreCase))
            {
                username = arg["--username=".Length..];
            }
            else if (string.Equals(arg, "--username", StringComparison.OrdinalIgnoreCase) && index + 1 < args.Length)
            {
                username = args[++index];
            }
            else
            {
                rest.Add(arg);
            }
        }
        if (string.IsNullOrWhiteSpace(username))
        {
            await errors.WriteLineAsync("Usage: AdoPulse.Api create-admin --username <name>   (the password is read from standard input)");
            return 1;
        }

        var password = await ReadPasswordAsync(username, input, output, errors, interactive);
        if (password is null)
        {
            return 1;
        }

        var configuration = CommandLineConfiguration.Build([.. rest]);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAdoPulseDatabase(configuration);
        services.AddLocalAccounts(configuration);
        services.AddScoped<AuditWriter>();
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();

        try
        {
            var db = scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>();
            if ((await db.Database.GetPendingMigrationsAsync(cancellationToken)).Any())
            {
                await errors.WriteLineAsync("The database has pending migrations. Run 'AdoPulse.Api migrate' first.");
                return 1;
            }

            var outcome = await scope.ServiceProvider.GetRequiredService<LocalAccountService>().CreateAsync(
                username, AppRoles.Admin, password, mustChangePassword: false, Actor, clientIp: null, cancellationToken);
            if (outcome.Errors is { } problems)
            {
                foreach (var (field, messages) in problems)
                {
                    await errors.WriteLineAsync($"{field}: {string.Join(" ", messages)}");
                }
                return 1;
            }
            await output.WriteLineAsync($"Created Admin '{outcome.User!.Username}'. Sign in with Auth:Mode set to LocalAccounts.");
            return 0;
        }
        catch (OptionsValidationException error)
        {
            foreach (var failure in error.Failures)
            {
                await errors.WriteLineAsync(failure);
            }
            return 1;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            // The type only: provider messages can include server and database names.
            await errors.WriteLineAsync($"Could not create the Admin ({error.GetType().Name}). Check the database settings.");
            return 1;
        }
    }

    private static async Task<string?> ReadPasswordAsync(
        string username, TextReader input, TextWriter output, TextWriter errors, bool interactive)
    {
        if (interactive)
        {
            await output.WriteAsync($"Password for {username}: ");
        }
        var password = await input.ReadLineAsync();
        if (string.IsNullOrEmpty(password))
        {
            await errors.WriteLineAsync("No password on standard input.");
            return null;
        }
        if (interactive)
        {
            await output.WriteAsync("Repeat the password: ");
            if (!string.Equals(await input.ReadLineAsync(), password, StringComparison.Ordinal))
            {
                await errors.WriteLineAsync("The passwords do not match.");
                return null;
            }
        }
        return password;
    }
}
