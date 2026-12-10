using Apollo.Contracts.Workers;
using Apollo.Infrastructure.Workers;

namespace Apollo.Analysis.Worker;

public class AnalysisLogger : ILoggerProxy
{
    public void Log(string message, LogSeverity severity) => WorkerEvents.Log(message, severity);
}
