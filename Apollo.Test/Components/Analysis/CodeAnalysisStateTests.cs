using System.Text.Json;
using Apollo.Components.Analysis;
using Apollo.Components.Console;
using Apollo.Components.Hosting;
using Apollo.Components.NuGet;
using Apollo.Components.Solutions;
using Apollo.Components.Solutions.Services;
using Apollo.Contracts.Analysis;
using Apollo.Contracts.Workers;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using MudBlazor;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Shouldly;
using Xunit;

namespace Apollo.Test.Components.Analysis;

public class CodeAnalysisStateTests
{
    private const string SolutionName = "Demo";
    private const string ProgramUri = "virtual/Demo/Program.cs";
    private const string Code = "class Program { }";
    private const string CompletionRequest = "{}";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly ICodeAnalysisWorker _worker = Substitute.For<ICodeAnalysisWorker>();
    private readonly ICodeAnalysisWorkerFactory _factory = Substitute.For<ICodeAnalysisWorkerFactory>();
    private readonly CodeAnalysisConsoleService _console = new(Substitute.For<IJsApiService>());
    private readonly List<string> _syncPayloads = [];
    private readonly SolutionsState _solutionsState;
    private readonly CodeAnalysisState _state;

    public CodeAnalysisStateTests()
    {
        _solutionsState = new SolutionsState(null!, new TestMessageBus(), Substitute.For<ISolutionSaveService>(), Substitute.For<IHostingService>());
        _solutionsState.Solutions.Add(new SolutionModel
        {
            Name = SolutionName,
            Items =
            [
                new Folder { Name = SolutionName, Uri = "virtual/Demo", Items = [] },
                new SolutionFile { Name = "Program.cs", Uri = ProgramUri, Data = Code }
            ]
        });
        _solutionsState.SwitchSolution(SolutionName);

        _worker.UpdateSolutionAsync(Arg.Do<string>(payload => _syncPayloads.Add(payload))).Returns(string.Empty);
        _worker.GetCompletionAsync(Arg.Any<string>(), Arg.Any<string>()).Returns(string.Empty);
        _worker.GetDiagnosticsAsync(Arg.Any<string>()).Returns(string.Empty);

        _factory.CreateAsync().Returns(_worker);

        var storage = Substitute.For<INuGetStorageService>();
        _state = new CodeAnalysisState(
            _factory,
            _console,
            new TestMessageBus(),
            _solutionsState,
            new UserAssemblyStore(),
            new NuGetState(Substitute.For<INuGetService>(), storage, NullLogger<NuGetState>.Instance),
            storage);
    }

    [Fact(DisplayName = "The first completion syncs the solution before requesting completions")]
    public async Task FirstCompletion_SyncsSolutionFirst()
    {
        await StartWorkerAsync();

        await _state.GetCompletionAsync(Code, CompletionRequest);

        Received.InOrder(() =>
        {
            _worker.UpdateSolutionAsync(Arg.Any<string>());
            _worker.GetCompletionAsync(Code, CompletionRequest);
        });
    }

    [Fact(DisplayName = "A completion with no solution changes does not sync again")]
    public async Task SecondCompletion_WithoutChanges_DoesNotSyncAgain()
    {
        await StartWorkerAsync();

        await _state.GetCompletionAsync(Code, CompletionRequest);
        await _state.GetCompletionAsync(Code, CompletionRequest);

        await _worker.Received(1).UpdateSolutionAsync(Arg.Any<string>());
    }

    [Fact(DisplayName = "Adding a file makes the next completion sync the new file")]
    public async Task AddFile_SyncsOnNextCompletion()
    {
        await StartWorkerAsync();
        await _state.GetCompletionAsync(Code, CompletionRequest);

        _solutionsState.AddFile("NewFile.cs", "public class NewFile { }");
        await _state.GetCompletionAsync(Code, CompletionRequest);

        _syncPayloads.Count.ShouldBe(2);
        LastSyncRequest().Solution.Items.ShouldContain(i => i.Path.EndsWith("NewFile.cs"));
    }

    [Fact(DisplayName = "A diagnostics pass does not cancel a pending solution sync")]
    public async Task Diagnostics_DoNotCancelPendingSync()
    {
        await StartWorkerAsync();
        await _state.GetCompletionAsync(Code, CompletionRequest);

        _solutionsState.AddFile("NewFile.cs", "public class NewFile { }");
        await _state.GetDiagnosticsAsync(_solutionsState.Project.ToContract(), ProgramUri);
        await _state.GetCompletionAsync(Code, CompletionRequest);

        _syncPayloads.Count.ShouldBe(2);
    }

    [Fact(DisplayName = "The sync names the active file when it is C#")]
    public async Task Sync_NamesActiveCSharpFile()
    {
        await StartWorkerAsync();

        await _state.GetCompletionAsync(Code, CompletionRequest);

        LastSyncRequest().ActiveDocumentPath.ShouldBe(ProgramUri);
    }

    [Fact(DisplayName = "The sync names no active file when the active file is not C#")]
    public async Task Sync_NamesNoActiveFile_WhenActiveFileIsRazor()
    {
        _solutionsState.AddFile("Counter.razor", "<h1>Counter</h1>");
        _solutionsState.ActiveFile = _solutionsState.Project.Files.First(f => f.Name == "Counter.razor");
        await StartWorkerAsync();

        await _state.GetCompletionAsync(Code, CompletionRequest);

        LastSyncRequest().ActiveDocumentPath.ShouldBeNull();
    }

    [Fact(DisplayName = "Starting analysis waits for the worker to initialize")]
    public async Task StartAsync_AwaitsInitialization()
    {
        await _state.StartAsync();

        await _worker.Received(1).InitializeAsync(Arg.Any<CancellationToken>());
        _state.IsReady.ShouldBeTrue();
    }

    [Fact(DisplayName = "A worker that fails to initialize leaves analysis not ready")]
    public async Task FailedInitialization_LeavesAnalysisNotReady()
    {
        _worker.InitializeAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new JSException("boom"));

        await Should.NotThrowAsync(() => _state.StartAsync());

        _state.IsReady.ShouldBeFalse();
        await _worker.Received(1).TerminateAsync();
    }

    [Fact(DisplayName = "A batch of worker logs reaches the analysis console with one notification")]
    public async Task WorkerLogs_ReachConsoleWithOneNotification()
    {
        Func<IReadOnlyList<LogMessage>, Task>? onLogs = null;
        _worker.OnLogs(Arg.Do<Func<IReadOnlyList<LogMessage>, Task>>(callback => onLogs = callback));
        await _state.StartAsync();
        var notifications = 0;
        _console.OnConsoleOutputReceived += _ => notifications++;

        await onLogs.ShouldNotBeNull()([
            new LogMessage("one", LogSeverity.Information, DateTimeOffset.UtcNow),
            new LogMessage("two", LogSeverity.Warning, DateTimeOffset.UtcNow)]);

        _console.Logs.TakeLast(2).Select(log => (log.Message, log.Severity))
            .ShouldBe([("one", ConsoleSeverity.Info), ("two", ConsoleSeverity.Warning)]);
        notifications.ShouldBe(1);
    }

    [Fact(DisplayName = "A worker that fails to be created leaves analysis not ready, and the next start retries")]
    public async Task FailedCreation_LeavesAnalysisRetryable()
    {
        _factory.CreateAsync().Returns(
            Task.FromException<ICodeAnalysisWorker>(new JSException("The worker did not start in time")),
            Task.FromResult(_worker));

        await Should.NotThrowAsync(() => _state.StartAsync());

        _state.IsReady.ShouldBeFalse();
        _console.Logs.ShouldContain(log => log.Severity == ConsoleSeverity.Error && log.Message == "Code analysis failed to start");
        await _state.StartAsync();
        _state.IsReady.ShouldBeTrue();
    }

    [Fact(DisplayName = "Starts that overlap create one worker")]
    public async Task ConcurrentStarts_CreateOneWorker()
    {
        var creating = new TaskCompletionSource<ICodeAnalysisWorker>();
        _factory.CreateAsync().Returns(creating.Task);

        var first = _state.StartAsync();
        var second = _state.StartAsync();
        creating.SetResult(_worker);
        await Task.WhenAll(first, second);

        await _factory.Received(1).CreateAsync();
        _state.IsReady.ShouldBeTrue();
    }

    [Fact(DisplayName = "Disabling analysis while it starts is not reported as a failed start")]
    public async Task DisabledDuringStart_IsNotReportedAsFailure()
    {
        var initializing = new TaskCompletionSource();
        _worker.InitializeAsync(Arg.Any<CancellationToken>()).Returns(initializing.Task);
        _worker.TerminateAsync().Returns(_ =>
        {
            initializing.TrySetException(new JSException("Worker terminated"));
            return Task.CompletedTask;
        });

        var start = _state.StartAsync();
        _state.Disabled = true;
        await start;

        _state.IsReady.ShouldBeFalse();
        _console.Logs.ShouldNotContain(log => log.Severity == ConsoleSeverity.Error);
    }

    private async Task StartWorkerAsync() => await _state.StartAsync();

    private SolutionSyncRequest LastSyncRequest()
    {
        _syncPayloads.ShouldNotBeEmpty();
        var request = JsonSerializer.Deserialize<SolutionSyncRequest>(_syncPayloads[^1], JsonOptions);
        request.ShouldNotBeNull();
        return request;
    }
}
