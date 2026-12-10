using System.Runtime.Versioning;
using Apollo.Contracts.Workers;
using Apollo.Infrastructure.Workers;

namespace Apollo.Compilation.Worker;

[SupportedOSPlatform("browser")]
public static class LogMessageWriter
{
    public static void Log(string message, LogSeverity severity = LogSeverity.Information)
        => WorkerEvents.Log(message, severity);
}
