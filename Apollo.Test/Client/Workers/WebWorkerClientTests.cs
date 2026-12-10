using Apollo.Client.Workers;
using Bunit;
using Microsoft.JSInterop;
using Shouldly;
using Xunit;

namespace Apollo.Test.Client.Workers;

public class WebWorkerClientTests : BunitContext
{
    private const string Assembly = "Apollo.Analysis.Worker";
    private const string Method = "Apollo.Analysis.Worker.AnalysisWorker.GetCompletionAsync";
    private const string TimedOut = $"Worker method '{Method}' timed out";
    private const string RejectionWithStack = $"{TimedOut}\nError: {TimedOut}\n    at http://localhost/workers/apollo-worker-client.js:42:24";

    private readonly BunitJSModuleInterop _module;
    private readonly BunitJSModuleInterop _worker;

    public WebWorkerClientTests()
    {
        _module = JSInterop.SetupModule("./workers/apollo-worker-client.js");
        _worker = _module.SetupModule("create", _ => true);
        _worker.SetupVoid("terminate").SetVoidResult();
    }

    [Fact(DisplayName = "Creating a client starts the worker for the given assembly")]
    public async Task CreateAsync_StartsTheWorkerForTheAssembly()
    {
        await using var client = await CreateClientAsync(_ => Task.CompletedTask);

        var create = _module.Invocations["create"].ShouldHaveSingleItem();
        create.Arguments[0].ShouldBeOfType<DotNetObjectReference<WorkerEventSink>>();
        create.Arguments[1].ShouldBe(Assembly);
        create.Arguments[2].ShouldBe(60000);
    }

    [Fact(DisplayName = "Invoking passes the method, its arguments and the timeout in milliseconds")]
    public async Task InvokeAsync_PassesMethodArgsAndTimeout()
    {
        _worker.Setup<string>("invoke", _ => true).SetResult("ok");
        await using var client = await CreateClientAsync(_ => Task.CompletedTask);

        var result = await client.InvokeAsync<string>(Method, ["a", "b"], WorkerTimeouts.Request);

        result.ShouldBe("ok");
        var invoke = _worker.Invocations["invoke"].ShouldHaveSingleItem();
        invoke.Arguments[0].ShouldBe(Method);
        invoke.Arguments[1].ShouldBe(new object?[] { "a", "b" });
        invoke.Arguments[2].ShouldBe(30000);
    }

    [Fact(DisplayName = "Invoking with no limit sends a timeout of -1")]
    public async Task InvokeAsync_WithNoLimit_SendsMinusOne()
    {
        _worker.Setup<string>("invoke", _ => true).SetResult("ok");
        await using var client = await CreateClientAsync(_ => Task.CompletedTask);

        await client.InvokeAsync<string>(Method, [], WorkerTimeouts.None);

        _worker.Invocations["invoke"].ShouldHaveSingleItem().Arguments[2].ShouldBe(-1);
    }

    [Fact(DisplayName = "A rejected request carries the worker's message without the script's stack")]
    public async Task InvokeAsync_Rejected_KeepsOnlyTheMessage()
    {
        _worker.Setup<string>("invoke", _ => true).SetException(new JSException(RejectionWithStack));
        await using var client = await CreateClientAsync(_ => Task.CompletedTask);

        var ex = await Should.ThrowAsync<JSException>(() => client.InvokeAsync<string>(Method, [], WorkerTimeouts.Request));

        ex.Message.ShouldBe(TimedOut);
    }

    [Fact(DisplayName = "A rejected request with no result carries the worker's message without the script's stack")]
    public async Task InvokeVoidAsync_Rejected_KeepsOnlyTheMessage()
    {
        _worker.SetupVoid("invoke", _ => true).SetException(new JSException(RejectionWithStack));
        await using var client = await CreateClientAsync(_ => Task.CompletedTask);

        var ex = await Should.ThrowAsync<JSException>(() => client.InvokeVoidAsync(Method, [], WorkerTimeouts.Request));

        ex.Message.ShouldBe(TimedOut);
    }

    [Fact(DisplayName = "Events from the worker reach the callback")]
    public async Task Events_ReachTheCallback()
    {
        IReadOnlyList<string>? received = null;
        await using var client = await CreateClientAsync(events =>
        {
            received = events;
            return Task.CompletedTask;
        });
        var sink = (DotNetObjectReference<WorkerEventSink>)_module.Invocations["create"].Single().Arguments[0]!;

        await sink.Value.OnWorkerEvents(["{}", "[]"]);

        received.ShouldBe(["{}", "[]"]);
    }

    [Fact(DisplayName = "Disposing the client terminates the worker")]
    public async Task DisposeAsync_TerminatesTheWorker()
    {
        var client = await CreateClientAsync(_ => Task.CompletedTask);

        await client.DisposeAsync();

        _worker.Invocations["terminate"].ShouldHaveSingleItem();
    }

    private Task<WebWorkerClient> CreateClientAsync(Func<IReadOnlyList<string>, Task> onEvents)
        => WebWorkerClient.CreateAsync(JSInterop.JSRuntime, Assembly, onEvents, WorkerTimeouts.RuntimeStart);
}
