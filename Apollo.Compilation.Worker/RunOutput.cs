using System.Globalization;
using Apollo.Contracts.Workers;

namespace Apollo.Compilation.Worker;

// Caps the console lines one run sends to the page, so a printing loop cannot flood it.
public sealed class RunOutput(int maxLines, Action<string, LogSeverity> post)
{
    public const int MaxLines = 10_000;

    private int _lines;

    public void StartRun() => _lines = 0;

    public void WriteLine(string line)
    {
        if (_lines < maxLines)
            post(line, LogSeverity.Information);
        else if (_lines == maxLines)
            post(string.Create(CultureInfo.InvariantCulture, $"Output truncated after {maxLines:N0} lines"), LogSeverity.Warning);
        else
            return;

        _lines++;
    }
}
