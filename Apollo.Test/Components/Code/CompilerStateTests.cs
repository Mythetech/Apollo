using System.Reflection;
using Apollo.Compilation;
using Apollo.Components.Analysis;
using Apollo.Components.Code;
using Apollo.Components.Console;
using Apollo.Components.Library.SampleProjects;
using Apollo.Components.NuGet;
using Apollo.Components.Solutions;
using Apollo.Components.Solutions.Events;
using Apollo.Contracts.Compilation;
using Apollo.Contracts.Workers;
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Microsoft.JSInterop;
using MudBlazor;
using Mythetech.Framework.Infrastructure.MessageBus;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Shouldly;
using Xunit;
using Solution = Apollo.Contracts.Solutions.Solution;

namespace Apollo.Test.Components.Code;

public class CompilerStateTests : ApolloBaseTestContext
{
    private readonly ICompilerWorkerFactory _factory = Substitute.For<ICompilerWorkerFactory>();
    private readonly ICompilerWorker _worker = Substitute.For<ICompilerWorker>();
    private readonly IMessageBus _bus = Substitute.For<IMessageBus>();
    private readonly FakeTimeProvider _time = new();
    private readonly INuGetStorageService _storage = Substitute.For<INuGetStorageService>();
    private readonly NuGetState _nuGet;
    private readonly ConsoleOutputService _console;
    private readonly SolutionModel _solution = TestingSampleProject.Create();
    private readonly CompilerState _state;

    public CompilerStateTests()
    {
        _factory.CreateAsync().Returns(_worker);
        _nuGet = new NuGetState(Substitute.For<INuGetService>(), _storage, Substitute.For<ILogger<NuGetState>>());
        _console = new ConsoleOutputService(JSInterop.JSRuntime, Substitute.For<IJsApiService>(), Substitute.For<IScrollManager>());
        _state = new CompilerState(
            _factory,
            _console,
            _bus,
            Substitute.For<ILogger<CompilerState>>(),
            Substitute.For<UserAssemblyStore>(),
            _nuGet,
            _time);
    }

    [Fact(DisplayName = "A build whose NuGet packages fail to load reports it and returns to idle")]
    public async Task Build_NuGetLoadFails_ReturnsToIdle()
    {
        _storage.GetInstalledPackagesAsync().Returns([new InstalledPackage { Id = "Pkg", Version = "1.0.0", AssemblyNames = ["Pkg.dll"] }]);
        await _nuGet.InitializeAsync();
        _storage.GetAssemblyDataAsync("Pkg", "1.0.0", "Pkg.dll").ThrowsAsync(new JSException("storage"));

        await Should.NotThrowAsync(() => _state.BuildAsync(_solution));

        _state.Status.ShouldBe(CompilerStatus.Idle);
        _console.Logs.ShouldContain(log => log.Severity == ConsoleSeverity.Error && log.Message == "Could not load the installed NuGet packages");
        await _worker.DidNotReceive().BuildAsync(Arg.Any<Solution>(), Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "A batch of worker logs reaches the console with one notification")]
    public async Task WorkerLogs_ReachConsoleWithOneNotification()
    {
        Func<IReadOnlyList<CompilerLog>, Task>? onLogs = null;
        _worker.OnLogs(Arg.Do<Func<IReadOnlyList<CompilerLog>, Task>>(callback => onLogs = callback)).Returns(_worker);
        await _state.StartAsync();
        var notifications = 0;
        _console.OnConsoleOutputReceived += _ => notifications++;

        await onLogs.ShouldNotBeNull()([new CompilerLog("one", LogSeverity.Information), new CompilerLog("two", LogSeverity.Warning)]);

        _console.Logs.TakeLast(2).Select(log => (log.Message, log.Severity))
            .ShouldBe([("one", ConsoleSeverity.Info), ("two", ConsoleSeverity.Warning)]);
        notifications.ShouldBe(1);
    }

    [Fact(DisplayName = "Starting waits for the worker to initialize")]
    public async Task StartAsync_AwaitsInitialization()
    {
        await _state.StartAsync();

        _state.Initialized.ShouldBeTrue();
        _state.Status.ShouldBe(CompilerStatus.Idle);
        await _worker.Received(1).InitializeAsync(Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "Concurrent starts create one worker")]
    public async Task ConcurrentStarts_CreateOneWorker()
    {
        var initializing = new TaskCompletionSource();
        _worker.InitializeAsync(Arg.Any<CancellationToken>()).Returns(initializing.Task);

        var first = _state.StartAsync();
        var second = _state.StartAsync();
        initializing.SetResult();
        await Task.WhenAll(first, second);

        await _factory.Received(1).CreateAsync();
    }

    [Fact(DisplayName = "A failed start leaves the compiler uninitialized, and the next start tries again")]
    public async Task FailedStart_LeavesCompilerUninitialized()
    {
        _worker.InitializeAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new JSException("boom"));

        await _state.StartAsync();

        _state.Status.ShouldBe(CompilerStatus.Uninitialized);
        _state.Initialized.ShouldBeFalse();
        await _state.StartAsync();
        await _factory.Received(2).CreateAsync();
    }

    [Fact(DisplayName = "A successful build publishes BuildCompleted and returns to idle")]
    public async Task Build_Success_PublishesBuildCompletedAndReturnsToIdle()
    {
        _worker.BuildAsync(Arg.Any<Solution>(), Arg.Any<CancellationToken>()).Returns(new CompilationReferenceResult(true, SampleAssembly()));

        await _state.BuildAsync(_solution);

        await _bus.Received(1).PublishAsync(Arg.Is<BuildCompleted>(m => m.Result.Success));
        _state.Status.ShouldBe(CompilerStatus.Idle);
    }

    [Fact(DisplayName = "A worker failure during a build returns to idle without publishing")]
    public async Task Build_WorkerFailure_ReturnsToIdleWithoutPublishing()
    {
        _worker.BuildAsync(Arg.Any<Solution>(), Arg.Any<CancellationToken>()).ThrowsAsync(new JSException("boom"));

        await _state.BuildAsync(_solution);

        _state.Status.ShouldBe(CompilerStatus.Idle);
        await _bus.DidNotReceive().PublishAsync(Arg.Any<BuildCompleted>());
    }

    [Fact(DisplayName = "A build requested while another is running is ignored")]
    public async Task Build_WhileBusy_IsIgnored()
    {
        var building = new TaskCompletionSource<CompilationReferenceResult>();
        _worker.BuildAsync(Arg.Any<Solution>(), Arg.Any<CancellationToken>()).Returns(building.Task);

        var first = _state.BuildAsync(_solution);
        await _state.BuildAsync(_solution);
        building.SetResult(new CompilationReferenceResult(false, null));
        await first;

        await _worker.Received(1).BuildAsync(Arg.Any<Solution>(), Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "A run builds, then executes")]
    public async Task Run_BuildsThenExecutes()
    {
        _worker.BuildAsync(Arg.Any<Solution>(), Arg.Any<CancellationToken>()).Returns(new CompilationReferenceResult(true, SampleAssembly()));
        _worker.ExecuteAsync(Arg.Any<CancellationToken>()).Returns(new ExecutionResult { Messages = ["hi"] });

        await _state.ExecuteAsync(_solution);

        _worker.ReceivedCalls()
            .Select(call => call.GetMethodInfo().Name)
            .Where(name => name is nameof(ICompilerWorker.BuildAsync) or nameof(ICompilerWorker.ExecuteAsync))
            .ShouldBe([nameof(ICompilerWorker.BuildAsync), nameof(ICompilerWorker.ExecuteAsync)]);
        _state.Status.ShouldBe(CompilerStatus.Idle);
    }

    [Fact(DisplayName = "A run requested during a build waits for it, then runs")]
    public async Task Run_DuringBuild_WaitsThenRuns()
    {
        var building = new TaskCompletionSource<CompilationReferenceResult>();
        _worker.BuildAsync(Arg.Any<Solution>(), Arg.Any<CancellationToken>())
            .Returns(building.Task, Task.FromResult(new CompilationReferenceResult(true, SampleAssembly())));
        _worker.ExecuteAsync(Arg.Any<CancellationToken>()).Returns(new ExecutionResult());

        var build = _state.BuildAsync(_solution);
        var run = _state.ExecuteAsync(_solution);
        await _worker.DidNotReceive().ExecuteAsync(Arg.Any<CancellationToken>());
        building.SetResult(new CompilationReferenceResult(false, null));
        await Task.WhenAll(build, run);

        await _worker.Received(2).BuildAsync(Arg.Any<Solution>(), Arg.Any<CancellationToken>());
        await _worker.Received(1).ExecuteAsync(Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "A run past the time limit terminates the worker and starts a new one")]
    public async Task Run_PastLimit_TerminatesAndRestartsWorker()
    {
        var replacement = Substitute.For<ICompilerWorker>();
        _factory.CreateAsync().Returns(_worker, replacement);
        _worker.BuildAsync(Arg.Any<Solution>(), Arg.Any<CancellationToken>()).Returns(new CompilationReferenceResult(true, SampleAssembly()));
        var executing = new TaskCompletionSource();
        _worker.ExecuteAsync(Arg.Any<CancellationToken>()).Returns(call =>
        {
            var never = new TaskCompletionSource<ExecutionResult>();
            call.Arg<CancellationToken>().Register(() => never.TrySetCanceled());
            executing.SetResult();
            return never.Task;
        });

        var run = _state.ExecuteAsync(_solution);
        await executing.Task;
        _time.Advance(TimeSpan.FromSeconds(CompilerState.MaxExecutionTime));
        await run;

        await _worker.Received(1).TerminateAsync();
        await _factory.Received(2).CreateAsync();
        _state.Status.ShouldBe(CompilerStatus.Idle);
    }

    private static byte[] SampleAssembly()
    {
        var references = new[]
        {
            MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(FactAttribute).Assembly.Location),
            MetadataReference.CreateFromFile(Assembly.Load("xunit.assert").Location),
            MetadataReference.CreateFromFile(typeof(NUnit.Framework.TestAttribute).Assembly.Location),
            MetadataReference.CreateFromFile(Assembly.Load("netstandard").Location),
            MetadataReference.CreateFromFile(Assembly.Load("System.Runtime").Location)
        };
        var result = new CompilationService().Compile(TestingSampleProject.Create().ToContract(), references);
        return result.Assembly ?? throw new InvalidOperationException("The sample project did not compile");
    }
}
