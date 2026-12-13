using Apollo.Components.Console;
using Apollo.Components.Hosting;
using Apollo.Components.Hosting.Events;
using Apollo.Components.Library.SampleProjects;
using Apollo.Components.NuGet;
using Apollo.Components.Solutions;
using Apollo.Contracts.Hosting;
using Apollo.Contracts.Workers;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Microsoft.JSInterop;
using MudBlazor;
using Mythetech.Framework.Infrastructure.MessageBus;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Shouldly;
using Xunit;

namespace Apollo.Test.Components.Hosting;

public class HostingServiceTests
{
    private readonly IHostingWorkerFactory _factory = Substitute.For<IHostingWorkerFactory>();
    private readonly IHostingWorker _worker = Substitute.For<IHostingWorker>();
    private readonly IMessageBus _bus = Substitute.For<IMessageBus>();
    private readonly FakeTimeProvider _time = new();
    private readonly WebHostConsoleService _console = new(Substitute.For<IJsApiService>());
    private readonly SolutionModel _solution = MinimalApiProject.Create();
    private readonly HostingService _service;

    public HostingServiceTests()
    {
        _factory.CreateAsync(Arg.Any<CancellationToken>()).Returns(_worker);
        _service = new HostingService(
            _factory,
            _console,
            _bus,
            new NuGetState(Substitute.For<INuGetService>(), Substitute.For<INuGetStorageService>(), NullLogger<NuGetState>.Instance),
            _time);
    }

    [Fact(DisplayName = "A run waits for the worker to initialize, then runs")]
    public async Task Run_AwaitsInitializationThenRuns()
    {
        await _service.RunAsync(_solution);

        _worker.ReceivedCalls()
            .Select(call => call.GetMethodInfo().Name)
            .Where(name => name is nameof(IHostingWorker.InitializeAsync) or nameof(IHostingWorker.RunAsync))
            .ShouldBe([nameof(IHostingWorker.InitializeAsync), nameof(IHostingWorker.RunAsync)]);
        _service.State.ShouldBe(HostingStates.Hosting);
    }

    [Fact(DisplayName = "Runs that arrive while the worker starts share one worker")]
    public async Task ConcurrentRuns_ShareOneWorker()
    {
        var initializing = new TaskCompletionSource();
        _worker.InitializeAsync(Arg.Any<CancellationToken>()).Returns(initializing.Task);

        var first = _service.RunAsync(_solution);
        var second = _service.RunAsync(_solution);
        initializing.SetResult();
        await Task.WhenAll(first, second);

        await _factory.Received(1).CreateAsync(Arg.Any<CancellationToken>());
        await _worker.Received(2).RunAsync(Arg.Any<string>());
    }

    [Fact(DisplayName = "A request returns the response body")]
    public async Task Send_ReturnsTheBody()
    {
        _worker.SendAsync(HttpMethodType.Get, "/ping", Arg.Any<string?>()).Returns("pong");
        await _service.RunAsync(_solution);

        var body = await _service.SendAsync(HttpMethodType.Get, "/ping");

        body.ShouldBe("pong");
    }

    [Fact(DisplayName = "A request that fails outside the worker is logged")]
    public async Task Send_FailedOutsideWorker_IsLogged()
    {
        _worker.SendAsync(HttpMethodType.Get, "/ping", Arg.Any<string?>()).ThrowsAsync(new System.Text.Json.JsonException("bad"));
        await _service.RunAsync(_solution);

        await _service.SendAsync(HttpMethodType.Get, "/ping");

        _console.Logs.ShouldContain(log => log.Severity == ConsoleSeverity.Error && log.Message == "The request to /ping failed");
    }

    [Fact(DisplayName = "A batch of worker logs reaches the Web Host console with one notification")]
    public async Task WorkerLogs_ReachConsoleWithOneNotification()
    {
        Func<IReadOnlyList<LogMessage>, Task>? onLogs = null;
        _worker.OnLogs(Arg.Do<Func<IReadOnlyList<LogMessage>, Task>>(callback => onLogs = callback));
        await _service.RunAsync(_solution);
        var notifications = 0;
        _console.OnConsoleOutputReceived += _ => notifications++;

        await onLogs.ShouldNotBeNull()([
            new LogMessage("one", LogSeverity.Information, DateTimeOffset.UtcNow),
            new LogMessage("two", LogSeverity.Warning, DateTimeOffset.UtcNow)]);

        _console.Logs.TakeLast(2).Select(log => (log.Message, log.Severity))
            .ShouldBe([("one", ConsoleSeverity.Info), ("two", ConsoleSeverity.Warning)]);
        notifications.ShouldBe(1);
    }

    [Fact(DisplayName = "Stopping stops the app and keeps the worker")]
    public async Task Stop_StopsTheApp()
    {
        await _service.RunAsync(_solution);

        await _service.StopAsync();

        _service.State.ShouldBe(HostingStates.Initialized);
        await _worker.Received(1).StopAsync(Arg.Any<CancellationToken>());
        await _worker.DidNotReceive().TerminateAsync();
    }

    [Fact(DisplayName = "A stop past the time limit terminates the worker, and the next run starts a new one")]
    public async Task Stop_PastLimit_TerminatesWorker()
    {
        var stopping = StopNeverFinishes();
        await _service.RunAsync(_solution);

        var stop = _service.StopAsync();
        await stopping;
        _time.Advance(HostingService.StopLimit);
        await stop;

        await _worker.Received(1).TerminateAsync();
        _service.State.ShouldBe(HostingStates.Uninitialized);
        await _service.RunAsync(_solution);
        await _factory.Received(2).CreateAsync(Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "A run rejected because a stop terminated the worker keeps the stop's state")]
    public async Task Run_RejectedByTermination_KeepsStopState()
    {
        var running = new TaskCompletionSource();
        _worker.RunAsync(Arg.Any<string>()).Returns(running.Task);
        var stopping = StopNeverFinishes();

        var run = _service.RunAsync(_solution);
        var stop = _service.StopAsync();
        await stopping;
        _time.Advance(HostingService.StopLimit);
        await stop;
        running.SetException(new JSException("Worker terminated"));

        await Should.NotThrowAsync(run);
        _service.State.ShouldBe(HostingStates.Uninitialized);
        await _bus.DidNotReceive().PublishAsync(Arg.Any<HostWorkerSolutionRunRequested>());
    }

    [Fact(DisplayName = "A failed initialization leaves the host uninitialized without running")]
    public async Task FailedInitialization_LeavesHostUninitialized()
    {
        _worker.InitializeAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new JSException("boom"));

        await _service.RunAsync(_solution);

        _service.State.ShouldBe(HostingStates.Uninitialized);
        await _worker.Received(1).TerminateAsync();
        await _worker.DidNotReceive().RunAsync(Arg.Any<string>());
    }

    [Fact(DisplayName = "A failed run returns to initialized without announcing the run")]
    public async Task FailedRun_ReturnsToInitializedWithoutPublishing()
    {
        _worker.RunAsync(Arg.Any<string>()).ThrowsAsync(new JSException("boom"));

        await _service.RunAsync(_solution);

        _service.State.ShouldBe(HostingStates.Initialized);
        await _bus.DidNotReceive().PublishAsync(Arg.Any<HostWorkerSolutionRunRequested>());
    }

    [Fact(DisplayName = "A failed stop terminates the worker")]
    public async Task FailedStop_TerminatesWorker()
    {
        _worker.StopAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new JSException("boom"));
        await _service.RunAsync(_solution);

        await _service.StopAsync();

        _service.State.ShouldBe(HostingStates.Uninitialized);
        await _worker.Received(1).TerminateAsync();
    }

    private Task StopNeverFinishes()
    {
        var stopping = new TaskCompletionSource();
        _worker.StopAsync(Arg.Any<CancellationToken>()).Returns(call =>
        {
            var never = new TaskCompletionSource();
            call.Arg<CancellationToken>().Register(() => never.TrySetCanceled());
            stopping.SetResult();
            return never.Task;
        });
        return stopping.Task;
    }
}
