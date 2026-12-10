using Apollo.Contracts.Workers;
using Apollo.Hosting.Logging;

namespace Apollo.Hosting;

public static class CompilationContext
{
    private static HostingConsoleService? _console;
    private static Action<WorkerEvent>? _eventSender;
    private static string? _requestBody;
    
    public static void SetConsole(HostingConsoleService console)
    {
        _console = console;
    }
    
    public static HostingConsoleService? GetConsole()
    {
        return _console;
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