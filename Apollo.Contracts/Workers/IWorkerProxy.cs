namespace Apollo.Contracts.Workers;

public interface IWorkerProxy
{
    void OnLogs(Func<IReadOnlyList<LogMessage>, Task> callback);
    void OnError(Func<string, Task> callback);
    Task InitializeAsync(CancellationToken cancellationToken = default);
    Task TerminateAsync();
}
