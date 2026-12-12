using AdoPulse.Api.Audit;
using AdoPulse.Api.Database;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AdoPulse.Api.Auth.LocalAccounts;

/// <summary>
/// <c>AdoPulse.Api create-admin --username &lt;name&gt; [--generate-password] [--if-missing]</c>: creates an enabled
/// local Admin (0 on success, 1 on any error). The password is read from standard input only, never from an argument
/// or an environment variable, so it stays out of shell history and process listings. With --generate-password
/// (F-075, for unattended setups such as the Docker demo) a random password is printed once and must be changed at the
/// first sign-in; with --if-missing an existing username is left unchanged and is not an error. Works in any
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
        var generate = false;
        var ifMissing = false;
        var rest = new List<string>();
        for (var index = 0; index < args.Length; index++)
        {
            var arg = args[index];
            if (arg.StartsWith("--password", StringComparison.OrdinalIgnoreCase))
            {
                await errors.WriteLineAsync("Do not pass the password as an argument. Type it when asked, or pipe it to standard input.");
                return 1;
            }
            if (string.Equals(arg, "--generate-password", StringComparison.OrdinalIgnoreCase))
            {
                generate = true;
            }
            else if (string.Equals(arg, "--if-missing", StringComparison.OrdinalIgnoreCase))
            {
                ifMissing = true;
            }
            else if (arg.StartsWith("--username=", StringComparison.OrdinalIgnoreCase))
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
            await errors.WriteLineAsync(
                "Usage: AdoPulse.Api create-admin --username <name> [--generate-password] [--if-missing]   (otherwise the password is read from standard input)");
            return 1;
        }

        var password = generate ? GeneratePassword() : await ReadPasswordAsync(username, input, output, errors, interactive);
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

            // Usernames compare ignoring case (NOCASE collation), as the account service does.
            var name = username.Trim();
            if (ifMissing && await db.Users.AnyAsync(user => user.Username == name, cancellationToken))
            {
                await output.WriteLineAsync($"The account '{name}' already exists; it was left unchanged.");
                return 0;
            }

            var outcome = await scope.ServiceProvider.GetRequiredService<LocalAccountService>().CreateAsync(
                username, AppRoles.Admin, password, mustChangePassword: generate, Actor, clientIp: null, cancellationToken);
            if (outcome.Errors is { } problems)
            {
                foreach (var (field, messages) in problems)
                {
                    await errors.WriteLineAsync($"{field}: {string.Join(" ", messages)}");
                }
                return 1;
            }
            await output.WriteLineAsync($"Created Admin '{outcome.User!.Username}'. Sign in with Auth:Mode set to LocalAccounts.");
            if (generate)
            {
                await output.WriteLineAsync($"Password (shown once): {password}");
                await output.WriteLineAsync("Change it when you first sign in.");
            }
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

    /// <summary>24 random letters and digits (about 142 bits), from the system's cryptographic generator.</summary>
    private static string GeneratePassword() =>
        System.Security.Cryptography.RandomNumberGenerator.GetString("ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789", 24);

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
