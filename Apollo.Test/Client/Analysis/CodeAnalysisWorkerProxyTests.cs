using Apollo.Client.Analysis;
using Apollo.Client.Workers;
using Apollo.Components.Analysis;
using Apollo.Contracts.Workers;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Shouldly;
using Xunit;

namespace Apollo.Test.Client.Analysis;

public class CodeAnalysisWorkerProxyTests : BunitContext
{
    private const string Exports = "Apollo.Analysis.Worker.AnalysisWorker.";

    private readonly BunitJSModuleInterop _module;
    private readonly BunitJSModuleInterop _worker;

    public CodeAnalysisWorkerProxyTests()
    {
        _module = JSInterop.SetupModule("./workers/apollo-worker-client.js");
        _worker = _module.SetupModule("create", _ => true);
        _worker.SetupVoid("terminate").SetVoidResult();
    }

    [Fact(DisplayName = "Initializing sends the app's base URI to the worker")]
    public async Task InitializeAsync_SendsTheBaseUri()
    {
        _worker.SetupVoid("invoke", inv => IsMethod(inv, "InitializeAsync")).SetVoidResult();
        var proxy = await CreateProxyAsync();

        await proxy.InitializeAsync();

        var invoke = _worker.Invocations["invoke"].ShouldHaveSingleItem();
        invoke.Arguments[1].ShouldBe(new object?[] { "http://localhost/" });
        invoke.Arguments[2].ShouldBe(120000);
    }

    [Fact(DisplayName = "A completion returns the worker's JSON")]
    public async Task GetCompletionAsync_ReturnsTheWorkerJson()
    {
        _worker.Setup<string>("invoke", inv => IsMethod(inv, "GetCompletionAsync")).SetResult("{\"x\":1}");
        var proxy = await CreateProxyAsync();

        var json = await proxy.GetCompletionAsync("code", "{}");

        json.ShouldBe("{\"x\":1}");
        var invoke = _worker.Invocations["invoke"].ShouldHaveSingleItem();
        invoke.Arguments[1].ShouldBe(new object?[] { "code", "{}" });
        invoke.Arguments[2].ShouldBe(30000);
    }

    [Fact(DisplayName = "A failed request is reported once and returns an empty result")]
    public async Task FailedRequest_ReportsOnceAndReturnsEmpty()
    {
        _worker.Setup<string>("invoke", inv => IsMethod(inv, "GetCompletionAsync")).SetException(new JSException("boom"));
        var proxy = await CreateProxyAsync();
        var errors = new List<string>();
        proxy.OnError(error =>
        {
            errors.Add(error);
            return Task.CompletedTask;
        });

        var json = await proxy.GetCompletionAsync("code", "{}");

        json.ShouldBeEmpty();
        errors.ShouldHaveSingleItem().ShouldContain("boom");
    }

    [Fact(DisplayName = "Log events in one batch reach the log callback once")]
    public async Task LogEvents_ReachOnLogsOnce()
    {
        var timestamp = new DateTimeOffset(2026, 12, 9, 10, 30, 0, TimeSpan.Zero);
        var proxy = await CreateProxyAsync();
        var received = new List<IReadOnlyList<LogMessage>>();
        proxy.OnLogs(logs =>
        {
            received.Add(logs);
            return Task.CompletedTask;
        });

        await EventSink().OnWorkerEvents([
            new WorkerLog("ready", LogSeverity.Debug, timestamp).ToJson(),
            new WorkerLog("loaded", LogSeverity.Information, timestamp).ToJson()]);

        received.ShouldHaveSingleItem().ShouldBe([
            new LogMessage("ready", LogSeverity.Debug, timestamp),
            new LogMessage("loaded", LogSeverity.Information, timestamp)]);
    }

    private async Task<ICodeAnalysisWorker> CreateProxyAsync()
    {
        var factory = new CodeAnalysisWorkerFactory(JSInterop.JSRuntime, Services.GetRequiredService<NavigationManager>());
        return await factory.CreateAsync();
    }

    private WorkerEventSink EventSink()
        => ((DotNetObjectReference<WorkerEventSink>)_module.Invocations["create"].Single().Arguments[0]!).Value;

    private static bool IsMethod(JSRuntimeInvocation invocation, string method)
        => invocation.Arguments[0] as string == Exports + method;
}
