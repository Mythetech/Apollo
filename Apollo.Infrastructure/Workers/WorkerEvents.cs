using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using Apollo.Contracts.Workers;

namespace Apollo.Infrastructure.Workers;

[SupportedOSPlatform("browser")]
public static partial class WorkerEvents
{
    public static void Post(WorkerEvent workerEvent) => PostJson(workerEvent.ToJson());

    public static void Log(string message, LogSeverity severity)
        => Post(new WorkerLog(message, severity, DateTimeOffset.UtcNow));

    [JSImport("postEvent", "apollo-worker")]
    private static partial void PostJson(string json);
}
