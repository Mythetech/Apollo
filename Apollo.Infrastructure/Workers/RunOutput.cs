using System.Globalization;
using Apollo.Contracts.Workers;

namespace Apollo.Infrastructure.Workers;

// Caps the console lines one run sends to the page, so a printing loop cannot flood it.
public sealed class RunOutput(int maxLines, Action<string, LogSeverity> post) : ILoggerProxy
{
    public const int MaxLines = 10_000;

    private int _lines;

    public void StartRun() => _lines = 0;

    public void WriteLine(string line) => Log(line, LogSeverity.Information);

    public void Log(string message, LogSeverity severity)
    {
        if (_lines < maxLines)
            post(message, severity);
        else if (_lines == maxLines)
            post(string.Create(CultureInfo.InvariantCulture, $"Output truncated after {maxLines:N0} lines"), LogSeverity.Warning);
        else
            return;

        _lines++;
    }
}
