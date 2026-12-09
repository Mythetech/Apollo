using Microsoft.JSInterop;

namespace Apollo.Client.Workers;

public sealed class WebWorkerClient : IAsyncDisposable
{
    private const string ModulePath = "./workers/apollo-worker-client.js";
    private const string CreateFunction = "create";
    private const string InvokeFunction = "invoke";
    private const string TerminateFunction = "terminate";

    private readonly IJSObjectReference _worker;
    private readonly DotNetObjectReference<WorkerEventSink> _events;

    private WebWorkerClient(IJSObjectReference worker, DotNetObjectReference<WorkerEventSink> events)
    {
        _worker = worker;
        _events = events;
    }

    public static async Task<WebWorkerClient> CreateAsync(IJSRuntime js, string assemblyName, Func<string, Task> onEvent, TimeSpan runtimeStartTimeout)
    {
        var events = DotNetObjectReference.Create(new WorkerEventSink(onEvent));
        try
        {
            await using var module = await js.InvokeAsync<IJSObjectReference>("import", ModulePath);
            var worker = await module.InvokeAsync<IJSObjectReference>(CreateFunction, events, assemblyName, ToMilliseconds(runtimeStartTimeout));
            return new WebWorkerClient(worker, events);
        }
        catch
        {
            events.Dispose();
            throw;
        }
    }

    public async Task<TResult> InvokeAsync<TResult>(string method, object?[] args, TimeSpan timeout, CancellationToken cancellationToken = default)
        => await _worker.InvokeAsync<TResult>(InvokeFunction, cancellationToken, method, args, ToMilliseconds(timeout));

    public async Task InvokeVoidAsync(string method, object?[] args, TimeSpan timeout, CancellationToken cancellationToken = default)
        => await _worker.InvokeVoidAsync(InvokeFunction, cancellationToken, method, args, ToMilliseconds(timeout));

    public async ValueTask DisposeAsync()
    {
        try
        {
            await _worker.InvokeVoidAsync(TerminateFunction);
            await _worker.DisposeAsync();
        }
        catch (JSDisconnectedException)
        {
        }

        _events.Dispose();
    }

    private static int ToMilliseconds(TimeSpan timeout) => (int)timeout.TotalMilliseconds;
}

public sealed class WorkerEventSink(Func<string, Task> onEvent)
{
    [JSInvokable]
    public async Task OnWorkerEvent(string json) => await onEvent(json);
}
