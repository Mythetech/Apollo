using System.Runtime.Versioning;
using Apollo.Contracts.Workers;
using Apollo.Infrastructure.Workers;

namespace Apollo.Hosting.Worker;

[SupportedOSPlatform("browser")]
public class HostingLogger : ILoggerProxy
{
    public void Log(string message, LogSeverity severity) => WorkerEvents.Log(message, severity);
}
