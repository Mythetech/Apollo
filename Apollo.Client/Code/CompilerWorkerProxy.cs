using System.Text.Json;
using Apollo.Client.Workers;
using Apollo.Components.Code;
using Apollo.Contracts.Compilation;
using Apollo.Contracts.Solutions;
using Apollo.Contracts.Workers;
using Microsoft.JSInterop;

namespace Apollo.Client.Code;

public sealed class CompilerWorkerProxy : ICompilerWorker
{
    private const string WorkerAssembly = "Apollo.Compilation.Worker";
    private const string Exports = "Apollo.Compilation.Worker.CompilerWorker.";

    private readonly string _baseUri;
    private WebWorkerClient _worker = null!;
    private Func<IReadOnlyList<CompilerLog>, Task>? _onLogs;
    private Func<string, Task>? _onError;
    private bool _terminated;

    private CompilerWorkerProxy(string baseUri)
    {
        _baseUri = baseUri;
    }

    internal static async Task<CompilerWorkerProxy> CreateAsync(IJSRuntime js, string baseUri)
    {
        var proxy = new CompilerWorkerProxy(baseUri);
        proxy._worker = await WebWorkerClient.CreateAsync(js, WorkerAssembly, proxy.HandleEventsAsync, WorkerTimeouts.RuntimeStart);
        return proxy;
    }

    public ICompilerWorker OnLogs(Func<IReadOnlyList<CompilerLog>, Task> callback)
    {
        _onLogs = callback;
        return this;
    }

    public ICompilerWorker OnError(Func<string, Task> callback)
    {
        _onError = callback;
        return this;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
        => await ReportFailuresAsync(() => _worker.InvokeVoidAsync(Exports + "InitializeAsync", [_baseUri], WorkerTimeouts.Initialize, cancellationToken));

    public async Task<CompilationReferenceResult> BuildAsync(Solution solution, CancellationToken cancellationToken = default)
    {
        var json = await ReportFailuresAsync(() => _worker.InvokeAsync<string>(
            Exports + "BuildAsync", [JsonSerializer.Serialize(solution)], WorkerTimeouts.None, cancellationToken));
        return Deserialize<CompilationReferenceResult>(json);
    }

    public async Task<ExecutionResult> ExecuteAsync(CancellationToken cancellationToken = default)
    {
        var json = await ReportFailuresAsync(() => _worker.InvokeAsync<string>(Exports + "Execute", [], WorkerTimeouts.None, cancellationToken));
        return Deserialize<ExecutionResult>(json);
    }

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

    private static T Deserialize<T>(string json)
        => JsonSerializer.Deserialize<T>(json) ?? throw new JsonException($"The compiler worker returned no {typeof(T).Name}");

    private async Task HandleEventsAsync(IReadOnlyList<string> events)
    {
        var logs = events
            .Select(WorkerEvent.FromJson)
            .OfType<WorkerLog>()
            .Select(log => new CompilerLog(log.Message, log.Severity))
            .ToList();

        if (logs.Count > 0 && _onLogs != null)
            await _onLogs(logs);
    }
}
