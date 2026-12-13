using Apollo.Contracts.Workers;
using Microsoft.Extensions.Logging;

namespace Apollo.Hosting;

public static class CompilationContext
{
    private static ILogger? _logger;
    private static Action<WorkerEvent>? _eventSender;
    private static string? _requestBody;
    
    public static void SetLogger(ILogger logger)
    {
        _logger = logger;
    }
    
    public static ILogger? GetLogger()
    {
        return _logger;
    }

    public static void SetEventSender(Action<WorkerEvent> sender)
    {
        _eventSender = sender;
    }
    
    public static void SendEvent(WorkerEvent workerEvent)
    {
        _eventSender?.Invoke(workerEvent);
    }

    public static void SetRequestBody(string? body)
    {
        _requestBody = body;
    }

    public static string? GetRequestBody()
    {
        return _requestBody;
    }
} 