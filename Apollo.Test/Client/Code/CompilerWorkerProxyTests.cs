using System.Text.Json;
using Apollo.Client.Code;
using Apollo.Client.Workers;
using Apollo.Components.Code;
using Apollo.Contracts.Compilation;
using Apollo.Contracts.Solutions;
using Apollo.Contracts.Workers;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Shouldly;
using Xunit;

namespace Apollo.Test.Client.Code;

public class CompilerWorkerProxyTests : BunitContext
{
    private const string Exports = "Apollo.Compilation.Worker.CompilerWorker.";

    private readonly BunitJSModuleInterop _module;
    private readonly BunitJSModuleInterop _worker;

    public CompilerWorkerProxyTests()
    {
        _module = JSInterop.SetupModule("./workers/apollo-worker-client.js");
        _worker = _module.SetupModule("create", _ => true);
        _worker.SetupVoid("terminate").SetVoidResult();
    }

    [Fact(DisplayName = "A build sends the solution as JSON with no time limit")]
    public async Task BuildAsync_SendsTheSolutionWithNoLimit()
    {
        var solution = new Solution { Name = "Demo", Items = [new SolutionItem { Path = "Program.cs", Content = "class P { }" }] };
        var built = new CompilationReferenceResult(true, [1, 2, 3], ["note"], TimeSpan.FromMilliseconds(5));
        _worker.Setup<string>("invoke", inv => IsMethod(inv, "BuildAsync")).SetResult(JsonSerializer.Serialize(built));
        var proxy = await CreateProxyAsync();

        var result = await proxy.BuildAsync(solution);

        var invoke = _worker.Invocations["invoke"].ShouldHaveSingleItem();
        var args = invoke.Arguments[1].ShouldBeOfType<object?[]>();
        JsonSerializer.Deserialize<Solution>(args.ShouldHaveSingleItem().ShouldBeOfType<string>()).ShouldBeEquivalentTo(solution);
        invoke.Arguments[2].ShouldBe(-1);
        result.ShouldBeEquivalentTo(built);
    }

    [Fact(DisplayName = "A run invokes Execute with no arguments and no time limit")]
    public async Task ExecuteAsync_InvokesExecuteWithNoArgs()
    {
        _worker.Setup<string>("invoke", inv => IsMethod(inv, "Execute"))
            .SetResult(JsonSerializer.Serialize(new ExecutionResult { Messages = ["hi"] }));
        var proxy = await CreateProxyAsync();

        var result = await proxy.ExecuteAsync();

        var invoke = _worker.Invocations["invoke"].ShouldHaveSingleItem();
        invoke.Arguments[1].ShouldBe(Array.Empty<object?>());
        invoke.Arguments[2].ShouldBe(-1);
        result.Messages.ShouldBe(["hi"]);
    }

    [Fact(DisplayName = "A batch of log events reaches the log callback once, as compiler logs")]
    public async Task LogEvents_ReachCallbackOnceAsCompilerLogs()
    {
        var proxy = await CreateProxyAsync();
        var batches = new List<IReadOnlyList<CompilerLog>>();
        proxy.OnLogs(logs =>
        {
            batches.Add(logs);
            return Task.CompletedTask;
        });

        await EventSink().OnWorkerEvents([
            new WorkerLog("x", LogSeverity.Information, DateTimeOffset.UtcNow).ToJson(),
            new WorkerLog("y", LogSeverity.Warning, DateTimeOffset.UtcNow).ToJson(),
        ]);

        batches.ShouldHaveSingleItem().ShouldBe([new CompilerLog("x", LogSeverity.Information), new CompilerLog("y", LogSeverity.Warning)]);
    }

    [Fact(DisplayName = "A failed build is reported once and rethrown")]
    public async Task FailedBuild_ReportsOnceAndRethrows()
    {
        _worker.Setup<string>("invoke", inv => IsMethod(inv, "BuildAsync")).SetException(new JSException("boom"));
        var proxy = await CreateProxyAsync();
        var errors = new List<string>();
        proxy.OnError(error =>
        {
            errors.Add(error);
            return Task.CompletedTask;
        });

        await Should.ThrowAsync<JSException>(() => proxy.BuildAsync(new Solution { Name = "Demo", Items = [] }));

        errors.ShouldHaveSingleItem().ShouldContain("boom");
    }

    private async Task<ICompilerWorker> CreateProxyAsync()
    {
        var factory = new CompilerWorkerFactory(JSInterop.JSRuntime, Services.GetRequiredService<NavigationManager>());
        return await factory.CreateAsync();
    }

    private WorkerEventSink EventSink()
        => ((DotNetObjectReference<WorkerEventSink>)_module.Invocations["create"].Single().Arguments[0]!).Value;

    private static bool IsMethod(JSRuntimeInvocation invocation, string method)
        => invocation.Arguments[0] as string == Exports + method;
}
