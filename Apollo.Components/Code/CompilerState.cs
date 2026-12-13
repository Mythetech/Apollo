using System.Diagnostics;
using System.Reflection;
using Apollo.Components.Analysis;
using Apollo.Components.Console;
using Apollo.Components.DynamicTabs.Commands;
using Mythetech.Framework.Infrastructure.MessageBus;
using Apollo.Components.NuGet;
using Apollo.Components.Solutions;
using Apollo.Components.Solutions.Events;
using Apollo.Contracts.Compilation;
using Apollo.Contracts.Solutions;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Microsoft.VisualStudio.TestPlatform.Utilities;
using MudBlazor.Extensions;
using Assembly = System.Reflection.Assembly;

namespace Apollo.Components.Code;

public enum CompilerStatus
{
    Uninitialized,
    Initializing,
    Idle,
    Building,
    Executing,
}

public class CompilerState
{
    private readonly ICompilerWorkerFactory _compilerWorkerFactory;
    private readonly ConsoleOutputService _console;
    private readonly IMessageBus _messageBus;
    private readonly ILogger<CompilerState> _logger;
    private readonly UserAssemblyStore _userAssemblyStore;
    private readonly NuGetState _nuGetState;
    private readonly TimeProvider _timeProvider;
    private readonly SemaphoreSlim _buildGate = new(1, 1);
    public event Func<Task>? OnCompilerStatusChanged;
    private bool _workerReady = false;
    private Task<bool>? _start;
    private bool _running;

    public const int MaxExecutionTime = 10;
    
    public bool Initialized => _workerReady;
    
    public bool CompilerReady => Status is CompilerStatus.Idle && Initialized;

    private async Task NotifyCompilerStatusChanged()
    {
        if(OnCompilerStatusChanged != null)
            await OnCompilerStatusChanged?.Invoke()!;
    }

    public CompilerStatus Status { get; private set; } = CompilerStatus.Uninitialized;

    private ICompilerWorker? _workerProxy;

    private readonly Stopwatch _stopwatch = Stopwatch.StartNew();

    public CompilerState(ICompilerWorkerFactory compilerWorkerFactory, ConsoleOutputService console,
        IMessageBus messageBus, ILogger<CompilerState> logger, UserAssemblyStore userAssemblyStore,
        NuGetState nuGetState, TimeProvider timeProvider)
    {
        _compilerWorkerFactory = compilerWorkerFactory;
        _console = console;
        _messageBus = messageBus;
        _logger = logger;
        _userAssemblyStore = userAssemblyStore;
        _nuGetState = nuGetState;
        _timeProvider = timeProvider;
    }

    public async Task StartAsync()
    {
        var start = _start ??= StartWorkerAsync();
        if (!await start && _start == start)
            _start = null;
    }

    private async Task<bool> StartWorkerAsync()
    {
        Status = CompilerStatus.Initializing;
        await NotifyCompilerStatusChanged();

        try
        {
            _workerProxy = await _compilerWorkerFactory.CreateAsync();
            _workerProxy.OnError(HandleError);
            _workerProxy.OnLogs(HandleLogsAsync);
            await _workerProxy.InitializeAsync();

            _workerReady = true;
            Status = CompilerStatus.Idle;
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Compiler failed to start");
            _console.AddLog("Compiler failed to start", ConsoleSeverity.Error);
            await TerminateWorkerAsync();
            Status = CompilerStatus.Uninitialized;
            return false;
        }
        finally
        {
            await NotifyCompilerStatusChanged();
        }
    }
    
    private async Task FocusConsoleTabAsync() => await _messageBus.PublishAsync(new FocusTab("Console Output"));
    
    public async Task BuildAsync(SolutionModel solution)
    {
        await StartAsync();
        await FocusConsoleTabAsync();

        if (Status != CompilerStatus.Idle || !await _buildGate.WaitAsync(0))
            return;

        try
        {
            await BuildWorkerAsync(solution);
        }
        finally
        {
            _buildGate.Release();
        }
    }

    public async Task ExecuteAsync(SolutionModel solution)
    {
        await StartAsync();

        if (_running)
            return;

        _running = true;
        await _buildGate.WaitAsync();
        try
        {
            if (Status != CompilerStatus.Idle)
                return;

            await FocusConsoleTabAsync();

            var build = await BuildWorkerAsync(solution);
            if (build?.Assembly != null)
                await RunWorkerAsync();
        }
        finally
        {
            _buildGate.Release();
            _running = false;
        }
    }

    private async Task<CompilationReferenceResult?> BuildWorkerAsync(SolutionModel solution)
    {
        Status = CompilerStatus.Building;
        await NotifyCompilerStatusChanged();

        try
        {
            _stopwatch.Restart();

            _console.AddLog("Requesting build", ConsoleSeverity.Debug);

            var references = await TryLoadNuGetReferencesAsync();
            if (references == null)
                return null;

            var contract = solution.ToContract();
            contract.NuGetReferences = references;

            if (contract.NuGetReferences.Count > 0)
            {
                _console.AddLog($"Including {contract.NuGetReferences.Count} NuGet assembly references", ConsoleSeverity.Debug);
            }

            var result = await _workerProxy!.BuildAsync(contract);
            await HandleBuildComplete(result);
            return result;
        }
        catch (JSException)
        {
            // The worker proxy has already reported it.
            return null;
        }
        finally
        {
            Status = CompilerStatus.Idle;
            await NotifyCompilerStatusChanged();
        }
    }

    private async Task<List<NuGetReference>?> TryLoadNuGetReferencesAsync()
    {
        try
        {
            return await LoadNuGetReferencesAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Loading the installed NuGet packages failed");
            _console.AddLog("Could not load the installed NuGet packages", ConsoleSeverity.Error);
            return null;
        }
    }

    private async Task<List<NuGetReference>> LoadNuGetReferencesAsync()
    {
        var references = new List<NuGetReference>();
        
        foreach (var package in _nuGetState.InstalledPackages)
        {
            foreach (var assemblyName in package.AssemblyNames)
            {
                var assemblyData = await _nuGetState.GetAssemblyDataAsync(package.Id, assemblyName);
                if (assemblyData != null)
                {
                    references.Add(new NuGetReference
                    {
                        PackageId = package.Id,
                        AssemblyName = assemblyName,
                        AssemblyData = assemblyData
                    });
                    _console.AddLog($"Loaded NuGet assembly: {assemblyName} from {package.Id}", ConsoleSeverity.Debug);
                }
            }
        }
        
        return references;
    }

    private Task HandleError(string error)
    {
        _console.AddLog(error, ConsoleSeverity.Error);
        return Task.CompletedTask;
    }

    private Task HandleLogsAsync(IReadOnlyList<CompilerLog> logs)
    {
        _console.AddLogs(logs.Select(log => (log.Message, (ConsoleSeverity)log.Severity)).ToList());
        return Task.CompletedTask;
    }

    private async Task HandleBuildComplete(CompilationReferenceResult result)
    {
        _logger.LogInformation($"Compilation result {result.Success}, {result.Assembly?.Length ?? 0} bytes, Diagnostics: {result?.Diagnostics?.Count}");
        
        _console.AddLog($"Build completed in {result.BuildTime.Milliseconds}ms", ConsoleSeverity.Debug);
        
        if (result.Success && result.Assembly != null)
        {
            try
            {
                var asm = Assembly.Load(result.Assembly);
                await _messageBus.PublishAsync(new BuildCompleted(new CompilationResult(true, asm)));
                
                await _userAssemblyStore.UpdateAssemblyAsync(result.Assembly);
                _console.AddLog("User assembly updated for intellisense", ConsoleSeverity.Debug);
            }
            catch (Exception ex)
            {
                _console.AddLog(ex.Message, ConsoleSeverity.Error);
                await _messageBus.PublishAsync(new BuildCompleted(new CompilationResult(false, default)));
            }
        }
        
        if (result.Assembly == null)
        {
            _console.AddLog("No assembly from build", ConsoleSeverity.Warning);
            foreach (string? log in result?.Diagnostics ?? [])
            {
                if(!string.IsNullOrWhiteSpace(log))
                    _console.AddLog(log, ConsoleSeverity.Info);
            }
        }
    }

    private async Task RunWorkerAsync()
    {
        Status = CompilerStatus.Executing;
        await NotifyCompilerStatusChanged();

        _console.AddLog("Starting execution of the compiled assembly...", ConsoleSeverity.Debug);
        _stopwatch.Restart();

        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(MaxExecutionTime), _timeProvider);
        try
        {
            var result = await _workerProxy!.ExecuteAsync(limit.Token);
            HandleExecuteCompleted(result);
        }
        catch (OperationCanceledException) when (limit.IsCancellationRequested)
        {
            _console.AddLog($"Execution exceeded max time of {MaxExecutionTime}s. Terminating worker...", ConsoleSeverity.Error);
            await TerminateWorkerAsync();
            _console.AddLog("Worker terminated due to timeout.", ConsoleSeverity.Debug);
            Status = CompilerStatus.Uninitialized;
            await NotifyCompilerStatusChanged();
            await StartAsync();
        }
        catch (JSException)
        {
            // The worker proxy has already reported it.
        }
        finally
        {
            _stopwatch.Stop();
            if (Status == CompilerStatus.Executing)
            {
                Status = CompilerStatus.Idle;
                await NotifyCompilerStatusChanged();
            }
        }
    }

    private void HandleExecuteCompleted(ExecutionResult result)
    {
        if (result.Messages?.Count > 0)
        {
            var severity = result.Error ? ConsoleSeverity.Error : ConsoleSeverity.Info;
            foreach (var message in result.Messages)
            {
                _console.AddLog(message, severity);
            }
        }
        
        if (result.Error)
        {
            _console.AddLog("Execution failed", ConsoleSeverity.Error);
        }
        else
        {
            _console.AddLog($"Worker completed in {result.ExecutionTime.Milliseconds}ms", ConsoleSeverity.Success);
        }
        
        _stopwatch.Stop();
        
        _console.AddLog($"Total request execution time {_stopwatch.ElapsedMilliseconds}ms", ConsoleSeverity.Debug);
    }
    
    private async Task TerminateWorkerAsync()
    {
        if (_workerProxy != null)
        {
            await _workerProxy.TerminateAsync();
            _workerProxy = null;
        }

        _workerReady = false;
        _start = null;
    }
}