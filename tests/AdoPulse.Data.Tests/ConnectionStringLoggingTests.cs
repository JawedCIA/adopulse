using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AdoPulse.Data.Tests;

public sealed class ConnectionStringLoggingTests
{
    private const string Sentinel = "sentinel-password-never-logged";

    [Fact]
    public async Task Connection_failures_never_reveal_the_password_in_logs_or_errors()
    {
        var logs = new CapturingLoggerProvider();
        using var loggerFactory = LoggerFactory.Create(builder => builder.AddProvider(logs).SetMinimumLevel(LogLevel.Trace));
        // The bundled SQLite library has no encryption, so opening a connection with a Password fails.
        var options = new DatabaseOptions
        {
            Provider = "Sqlite",
            ConnectionString = $"Data Source={Path.Combine(Path.GetTempPath(), "adopulse-never-created.db")};Mode=ReadOnly;Password={Sentinel}",
        };
        await using var context = AdoPulseDbContextFactory.Create(options, loggerFactory: loggerFactory);

        var error = await Record.ExceptionAsync(() => context.AgentSnapshots.CountAsync(TestContext.Current.CancellationToken));

        Assert.NotNull(error);
        Assert.DoesNotContain(Sentinel, error.ToString(), StringComparison.Ordinal);
        Assert.NotEmpty(logs.Messages);
        Assert.DoesNotContain(logs.Messages, message => message.Contains(Sentinel, StringComparison.Ordinal));
    }

    [Fact]
    public void Validation_messages_never_echo_the_connection_string()
    {
        var options = new DatabaseOptions { Provider = "Oracle", ConnectionString = $"Data Source=x.db;Password={Sentinel}" };

        var errors = options.Validate();

        Assert.NotEmpty(errors);
        Assert.DoesNotContain(errors, error => error.Contains(Sentinel, StringComparison.Ordinal));
    }

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public List<string> Messages { get; } = [];

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(Messages);

        public void Dispose()
        {
        }

        private sealed class CapturingLogger(List<string> messages) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                lock (messages)
                {
                    messages.Add(formatter(state, exception) + exception);
                }
            }
        }
    }
}
