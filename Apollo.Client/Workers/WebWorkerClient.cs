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

    public static async Task<WebWorkerClient> CreateAsync(IJSRuntime js, string assemblyName, Func<IReadOnlyList<string>, Task> onEvents, TimeSpan runtimeStartTimeout)
    {
        var events = DotNetObjectReference.Create(new WorkerEventSink(onEvents));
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
    {
        try
        {
            return await _worker.InvokeAsync<TResult>(InvokeFunction, cancellationToken, method, args, ToMilliseconds(timeout));
        }
        catch (JSException ex)
        {
            throw WithoutStack(ex);
        }
    }

    public async Task InvokeVoidAsync(string method, object?[] args, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        try
        {
            await _worker.InvokeVoidAsync(InvokeFunction, cancellationToken, method, args, ToMilliseconds(timeout));
        }
        catch (JSException ex)
        {
            throw WithoutStack(ex);
        }
    }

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

    // Blazor appends the JS stack to a rejected promise's message; the worker's message is the first line.
    private static JSException WithoutStack(JSException ex) => new(ex.Message.Split('\n', 2)[0], ex);

    private static int ToMilliseconds(TimeSpan timeout) => (int)timeout.TotalMilliseconds;
}

public sealed class WorkerEventSink(Func<IReadOnlyList<string>, Task> onEvents)
{
    [JSInvokable]
    public async Task OnWorkerEvents(string[] events) => await onEvents(events);
}
