using System.Text.Json;
using Apollo.Client.Workers;
using Apollo.Components.Hosting;
using Apollo.Contracts.Hosting;
using Apollo.Contracts.Workers;
using Apollo.Hosting;
using Microsoft.JSInterop;

namespace Apollo.Client.Hosting;

public sealed class HostingWorkerProxy : IHostingWorker
{
    private const string WorkerAssembly = "Apollo.Hosting.Worker";
    private const string Exports = "Apollo.Hosting.Worker.HostingWorker.";

    private readonly string _baseUri;
    private WebWorkerClient _worker = null!;
    private Func<IReadOnlyList<LogMessage>, Task>? _onLogs;
    private Func<string, Task>? _onError;
    private Func<IReadOnlyList<RouteInfo>, Task>? _onRoutesDiscovered;
    private bool _terminated;

    private HostingWorkerProxy(string baseUri)
    {
        _baseUri = baseUri;
    }

    internal static async Task<HostingWorkerProxy> CreateAsync(IJSRuntime js, string baseUri)
    {
        var proxy = new HostingWorkerProxy(baseUri);
        proxy._worker = await WebWorkerClient.CreateAsync(js, WorkerAssembly, proxy.HandleEventsAsync, WorkerTimeouts.RuntimeStart);
        return proxy;
    }

    public void OnLogs(Func<IReadOnlyList<LogMessage>, Task> callback) => _onLogs = callback;

    public void OnError(Func<string, Task> callback) => _onError = callback;

    public void OnRoutesDiscovered(Func<IReadOnlyList<RouteInfo>, Task> callback) => _onRoutesDiscovered = callback;

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
        => await ReportFailuresAsync(() => _worker.InvokeVoidAsync(Exports + "InitializeAsync", [_baseUri], WorkerTimeouts.Initialize, cancellationToken));

    public async Task RunAsync(string solutionJson)
        => await ReportFailuresAsync(() => _worker.InvokeVoidAsync(Exports + "RunAsync", [solutionJson], WorkerTimeouts.None));

    public async Task<string> SendAsync(HttpMethodType method, string path, string? body = default)
    {
        var request = JsonSerializer.Serialize(new RouteRequest(method, path, body));
        var json = await ReportFailuresAsync(() => _worker.InvokeAsync<string>(Exports + "HandleRequest", [request], WorkerTimeouts.Request));
        var response = JsonSerializer.Deserialize<RouteResponse>(json)
                       ?? throw new JsonException("The hosting worker returned no response");
        return response.Body;
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
        => await ReportFailuresAsync(() => _worker.InvokeVoidAsync(Exports + "StopAsync", [], WorkerTimeouts.None, cancellationToken));

    public async Task TerminateAsync()
    {
        _terminated = true;
        await _worker.DisposeAsync();
    }

    private async Task ReportFailuresAsync(Func<Task> request)
    {
        try
        {
            await request();
        }
        catch (JSException ex)
        {
            await ReportAsync(ex);
            throw;
        }
    }

    private async Task<T> ReportFailuresAsync<T>(Func<Task<T>> request)
    {
        try
        {
            return await request();
        }
        catch (JSException ex)
        {
            await ReportAsync(ex);
            throw;
        }
    }

    private async Task ReportAsync(JSException ex)
    {
        if (!_terminated && _onError != null)
            await _onError(ex.Message);
    }

    private async Task HandleEventsAsync(IReadOnlyList<string> events)
    {
        var logs = new List<LogMessage>();
        foreach (var workerEvent in events.Select(WorkerEvent.FromJson))
        {
            if (workerEvent is WorkerLog log)
            {
                logs.Add(new LogMessage(log.Message, log.Severity, log.Timestamp));
                continue;
            }

            await FlushLogsAsync(logs);
            if (workerEvent is RoutesDiscovered discovered && _onRoutesDiscovered != null)
                await _onRoutesDiscovered(discovered.Routes);
        }

        await FlushLogsAsync(logs);
    }

    private async Task FlushLogsAsync(List<LogMessage> logs)
    {
        if (logs.Count == 0)
            return;

        var batch = logs.ToList();
        logs.Clear();
        if (_onLogs != null)
            await _onLogs(batch);
    }
}
