using Microsoft.Extensions.Logging;

namespace AdoPulse.Api.Tests;

/// <summary>Collects every log message, at every level, so tests can prove a secret never reaches the logs.</summary>
public sealed class CapturingLogger : ILoggerProvider
{
    private readonly List<string> _messages = [];

    /// <summary>
    /// A copy of the messages so far, taken under the lock the loggers write with. The host can still be logging
    /// (for example "request finished" after a response is sent) while a test reads, and enumerating the live list
    /// during a write would throw.
    /// </summary>
    public IReadOnlyList<string> Messages
    {
        get
        {
            lock (_messages)
            {
                return [.. _messages];
            }
        }
    }

    public ILogger CreateLogger(string categoryName) => new Logger(_messages);

    public void Dispose()
    {
    }

    private sealed class Logger(List<string> messages) : ILogger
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
