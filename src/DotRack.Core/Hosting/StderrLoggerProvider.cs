using Microsoft.Extensions.Logging;

namespace DotRack.Core.Hosting;

/// <summary>
/// Lightweight <see cref="ILoggerProvider"/> that routes all log entries strictly to an injected <c>stderr</c>
/// <see cref="TextWriter"/>, guaranteeing zero log pollution on <c>stdout</c>.
/// </summary>
internal sealed class StderrLoggerProvider : ILoggerProvider
{
    private readonly TextWriter _standardError;
    private readonly LogLevel _minimumLevel;
    private readonly object _writeLock = new();

    public StderrLoggerProvider(TextWriter standardError, LogLevel minimumLevel)
    {
        ArgumentNullException.ThrowIfNull(standardError);
        _standardError = standardError;
        _minimumLevel = minimumLevel;
    }

    public ILogger CreateLogger(string categoryName)
    {
        return new StderrLogger(categoryName, _standardError, _minimumLevel, _writeLock);
    }

    public void Dispose()
    {
        // Does not own _standardError lifetime.
    }

    private sealed class StderrLogger(
        string categoryName,
        TextWriter standardError,
        LogLevel minimumLevel,
        object writeLock) : ILogger
    {
        public IDisposable BeginScope<TState>(TState state)
            where TState : notnull
            => NullScope.Instance;

        public bool IsEnabled(LogLevel logLevel)
        {
            return logLevel != LogLevel.None && logLevel >= minimumLevel;
        }

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            ArgumentNullException.ThrowIfNull(formatter);
            var message = formatter(state, exception);
            if (string.IsNullOrEmpty(message) && exception is null)
            {
                return;
            }

            var levelTag = logLevel switch
            {
                LogLevel.Trace => "trce",
                LogLevel.Debug => "dbug",
                LogLevel.Information => "info",
                LogLevel.Warning => "warn",
                LogLevel.Error => "fail",
                LogLevel.Critical => "crit",
                _ => "info",
            };

            lock (writeLock)
            {
                standardError.WriteLine($"[{levelTag}] {categoryName}: {message}");
                if (exception is not null)
                {
                    standardError.WriteLine(exception.ToString());
                }

                standardError.Flush();
            }
        }
    }

    private sealed class NullScope : IDisposable
    {
        public static NullScope Instance { get; } = new();

        public void Dispose()
        {
        }
    }
}
