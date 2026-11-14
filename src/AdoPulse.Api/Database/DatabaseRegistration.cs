using AdoPulse.Data;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace AdoPulse.Api.Database;

public static class DatabaseRegistration
{
    /// <summary>Binds and validates database settings (failing fast at startup) and registers the context and retention.</summary>
    public static IServiceCollection AddAdoPulseDatabase(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<DatabaseOptions>()
            .Bind(configuration.GetSection(DatabaseOptions.SectionName))
            .Configure(options =>
            {
                options.ConnectionString ??= configuration.GetConnectionString("AdoPulse");
                options.MigrationsConnectionString ??= configuration.GetConnectionString("AdoPulseMigrations");
            })
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<DatabaseOptions>, DatabaseOptionsValidator>();

        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped(provider => AdoPulseDbContextFactory.Create(
            provider.GetRequiredService<IOptions<DatabaseOptions>>().Value,
            forMigrations: false,
            provider.GetRequiredService<ILoggerFactory>()));
        services.AddScoped<RetentionService>();
        return services;
    }

    private sealed class DatabaseOptionsValidator : IValidateOptions<DatabaseOptions>
    {
        public ValidateOptionsResult Validate(string? name, DatabaseOptions options)
        {
            var errors = options.Validate();
            return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
        }
    }
}
