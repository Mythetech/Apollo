using Apollo.Contracts.Workers;
using Microsoft.Extensions.Logging;

namespace Apollo.Infrastructure.Workers;

// Sends a worker's log entries to the page console.
public sealed class WorkerLogger(Action<string, LogSeverity> post) : ILogger
{
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (!IsEnabled(logLevel))
            return;

        var message = formatter(state, exception);
        post(exception == null ? message : $"{message}: {exception.Message}", ToSeverity(logLevel));
    }

    private static LogSeverity ToSeverity(LogLevel logLevel) => logLevel switch
    {
        LogLevel.Trace => LogSeverity.Trace,
        LogLevel.Debug => LogSeverity.Debug,
        LogLevel.Information => LogSeverity.Information,
        LogLevel.Warning => LogSeverity.Warning,
        _ => LogSeverity.Error,
    };
}
