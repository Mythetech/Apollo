using System.Text.Json;
using Apollo.Client.Hosting;
using Apollo.Client.Workers;
using Apollo.Components.Hosting;
using Apollo.Contracts.Hosting;
using Apollo.Contracts.Workers;
using Apollo.Hosting;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Shouldly;
using Xunit;

namespace Apollo.Test.Client.Hosting;

public class HostingWorkerProxyTests : BunitContext
{
    private const string Exports = "Apollo.Hosting.Worker.HostingWorker.";

    private readonly BunitJSModuleInterop _module;
    private readonly BunitJSModuleInterop _worker;

    public HostingWorkerProxyTests()
    {
        _module = JSInterop.SetupModule("./workers/apollo-worker-client.js");
        _worker = _module.SetupModule("create", _ => true);
        _worker.SetupVoid("terminate").SetVoidResult();
    }

    [Fact(DisplayName = "A request returns the response body within the request limit")]
    public async Task SendAsync_ReturnsResponseBody()
    {
        _worker.Setup<string>("invoke", inv => IsMethod(inv, "HandleRequest"))
            .SetResult(JsonSerializer.Serialize(new RouteResponse("pong", 200)));
        var proxy = await CreateProxyAsync();

        var body = await proxy.SendAsync(HttpMethodType.Get, "/ping");

        body.ShouldBe("pong");
        var invoke = _worker.Invocations["invoke"].ShouldHaveSingleItem();
        invoke.Arguments[2].ShouldBe(30000);
    }

    [Fact(DisplayName = "A run has no time limit")]
    public async Task RunAsync_HasNoLimit()
    {
        _worker.SetupVoid("invoke", inv => IsMethod(inv, "RunAsync")).SetVoidResult();
        var proxy = await CreateProxyAsync();

        await proxy.RunAsync("{}");

        _worker.Invocations["invoke"].ShouldHaveSingleItem().Arguments[2].ShouldBe(-1);
    }

    [Fact(DisplayName = "A routes event reaches the routes callback")]
    public async Task RoutesEvent_ReachesOnRoutesDiscovered()
    {
        var route = new RouteInfo("/ping", HttpMethodType.Get, "string");
        var proxy = await CreateProxyAsync();
        IReadOnlyList<RouteInfo>? received = null;
        proxy.OnRoutesDiscovered(routes =>
        {
            received = routes;
            return Task.CompletedTask;
        });

        await EventSink().OnWorkerEvents([new RoutesDiscovered([route]).ToJson()]);

        received.ShouldNotBeNull().ShouldHaveSingleItem().ShouldBe(route);
    }

    [Fact(DisplayName = "Logs in one batch reach the log callback together, in order with routes")]
    public async Task LogEvents_ReachOnLogsTogether_InOrderWithRoutes()
    {
        var timestamp = new DateTimeOffset(2026, 12, 12, 10, 30, 0, TimeSpan.Zero);
        string Log(string message) => new WorkerLog(message, LogSeverity.Information, timestamp).ToJson();
        var proxy = await CreateProxyAsync();
        var calls = new List<string>();
        proxy.OnLogs(logs =>
        {
            calls.Add(string.Join(",", logs.Select(log => log.Message)));
            return Task.CompletedTask;
        });
        proxy.OnRoutesDiscovered(_ =>
        {
            calls.Add("routes");
            return Task.CompletedTask;
        });

        await EventSink().OnWorkerEvents([Log("one"), Log("two"), new RoutesDiscovered([]).ToJson(), Log("three")]);

        calls.ShouldBe(["one,two", "routes", "three"]);
    }

    [Fact(DisplayName = "A stop canceled by the caller is not reported")]
    public async Task StopAsync_CanceledByCaller_IsNotReported()
    {
        _worker.SetupVoid("invoke", inv => IsMethod(inv, "StopAsync")).SetCanceled();
        var proxy = await CreateProxyAsync();
        var errors = new List<string>();
        proxy.OnError(error =>
        {
            errors.Add(error);
            return Task.CompletedTask;
        });

        await Should.ThrowAsync<TaskCanceledException>(() => proxy.StopAsync(new CancellationToken(canceled: true)));

        errors.ShouldBeEmpty();
    }

    private async Task<IHostingWorker> CreateProxyAsync()
    {
        var factory = new HostingWorkerFactory(JSInterop.JSRuntime, Services.GetRequiredService<NavigationManager>());
        return await factory.CreateAsync(CancellationToken.None);
    }

    private WorkerEventSink EventSink()
        => ((DotNetObjectReference<WorkerEventSink>)_module.Invocations["create"].Single().Arguments[0]!).Value;

    private static bool IsMethod(JSRuntimeInvocation invocation, string method)
        => invocation.Arguments[0] as string == Exports + method;
}
