using System.Text.Json;
using Apollo.Components.Console;
using Apollo.Components.DynamicTabs.Commands;
using Apollo.Components.Hosting.Events;
using Mythetech.Framework.Infrastructure.MessageBus;
using Apollo.Components.NuGet;
using Apollo.Components.Solutions;
using Apollo.Contracts.Hosting;
using Apollo.Contracts.Solutions;
using Apollo.Contracts.Workers;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace Apollo.Components.Hosting;

public interface IHostingService
{
    public bool Hosting { get; }
    public List<RouteViewModel>? Routes { get; }
    public TimeSpan Uptime { get; }
    public event Func<Task>? OnHostingStateChanged;
    
    public event Func<Task> OnRoutesChanged;
    public event Action<TimeSpan>? OnUptimeChanged;
    public HostingStates State { get; }
    public Task RunAsync(SolutionModel solution);

    public Task StopAsync();

    public Task<string> SendAsync(HttpMethodType method, string path, string? content = default);
}

public class HostingService : IHostingService
{
    public static readonly TimeSpan StopLimit = TimeSpan.FromSeconds(5);

    private readonly IHostingWorkerFactory _factory;
    private readonly WebHostConsoleService _console;
    private readonly IMessageBus _bus;
    private readonly NuGetState _nuGetState;
    private readonly TimeProvider _timeProvider;
    private IHostingWorker? _hostingWorker;
    private Task<IHostingWorker?>? _start;
    private System.Timers.Timer? _uptimeTimer;
    private DateTime _startTime;
    
    private IReadOnlyList<RouteViewModel>? _routes = default;

    public List<RouteViewModel>? Routes => _routes?.ToList();

    public bool Hosting => State == HostingStates.Hosting;

    public event Func<Task>? OnHostingStateChanged;
    
    public event Func<Task>? OnRoutesChanged;
    
    public TimeSpan Uptime { get; private set; }
    public event Action<TimeSpan>? OnUptimeChanged;

    protected async Task NotifyStateChangedAsync()
    {
        if(OnHostingStateChanged != null)
            await OnHostingStateChanged.Invoke();
    }

    protected async Task NotifyRoutesChangedAsync()
    {
        if(_routes?.Any() == true) 
            await _bus.PublishAsync(new FocusTab("Web Api"));
        
        if(OnRoutesChanged != null)
            await OnRoutesChanged.Invoke();
    }

    public HostingService(IHostingWorkerFactory factory, WebHostConsoleService console, IMessageBus bus, NuGetState nuGetState,
        TimeProvider timeProvider)
    {
        _factory = factory;
        _console = console;
        _bus = bus;
        _nuGetState = nuGetState;
        _timeProvider = timeProvider;
        State = HostingStates.Uninitialized;
    }

    public HostingStates State { get; set; }

    public async Task RunAsync(SolutionModel solution)
    {
        var start = _start ??= InitializeWorkerAsync();
        var worker = await start;
        if (worker == null)
        {
            if (_start == start)
                _start = null;
            return;
        }

        State = HostingStates.Hosting;
        _startTime = DateTime.UtcNow;
        StartUptimeTimer();
        
        await NotifyStateChangedAsync();
        
        var contract = solution.ToContract();
        contract.NuGetReferences = await LoadNuGetReferencesAsync();

        try
        {
            await worker.RunAsync(JsonSerializer.Serialize(contract));
        }
        catch (JSException)
        {
            if (_hostingWorker != worker)
            {
                _console.AddDebug("The Web API run ended when the host restarted");
                return;
            }

            StopUptimeTimer();
            State = HostingStates.Initialized;
            await NotifyStateChangedAsync();
            return;
        }
        
        await _bus.PublishAsync(new HostWorkerSolutionRunRequested(contract));  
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
                }
            }
        }
        
        return references;
    }

    public async Task StopAsync()
    {
        if (State != HostingStates.Hosting)
            return;

        StopUptimeTimer();
        
        if (_hostingWorker == null)
            return;

        using var limit = new CancellationTokenSource(StopLimit, _timeProvider);
        try
        {
            await _hostingWorker.StopAsync(limit.Token);
            State = HostingStates.Initialized;
        }
        catch (OperationCanceledException) when (limit.IsCancellationRequested)
        {
            _console.AddWarning("The Web API did not stop in time, restarting the host");
            await TerminateWorkerAsync();
        }
        catch (JSException)
        {
            // The worker proxy has already reported it.
            await TerminateWorkerAsync();
        }
        
        await NotifyStateChangedAsync();
    }

    private async Task TerminateWorkerAsync()
    {
        var worker = _hostingWorker;
        _hostingWorker = null;
        _start = null;
        State = HostingStates.Uninitialized;
        if (worker != null)
            await worker.TerminateAsync();
    }

    private async Task<IHostingWorker?> InitializeWorkerAsync()
    {
        State = HostingStates.Initializing;
        await _bus.PublishAsync(new FocusTab("Web Host"));

        IHostingWorker? worker = null;
        try
        {
            worker = await _factory.CreateAsync(CancellationToken.None);
            worker.OnError(s =>
            {
                _console.AddError(s);
                return Task.CompletedTask;
            });
            worker.OnLogs(HandleLogsAsync);
            worker.OnRoutesDiscovered(HandleRoutesDiscovered);

            _console.AddDebug("Host service started worker");

            await worker.InitializeAsync();
            _hostingWorker = worker;
            State = HostingStates.Initialized;
            return worker;
        }
        catch (Exception)
        {
            _console.AddError("The web host failed to start");
            if (worker != null)
                await worker.TerminateAsync();

            State = HostingStates.Uninitialized;
            await NotifyStateChangedAsync();
            return null;
        }
    }

    private Task HandleLogsAsync(IReadOnlyList<LogMessage> logs)
    {
        _console.AddLogs(logs.Select(log => (log.Message, (ConsoleSeverity)log.Severity)).ToList());
        return Task.CompletedTask;
    }

    protected async Task HandleRoutesDiscovered(IReadOnlyList<RouteInfo> routes)
    {
        //_console.AddDebug($"Routes: {JsonSerializer.Serialize(routes)}");
        _console.AddInfo($"Discovered {routes.Count} routes");
        _routes = routes.Select(x => x.ToViewModel()).ToList();
        await NotifyRoutesChangedAsync();

        await _bus.PublishAsync(new WebHostReady());
    }

    public async Task<string> SendAsync(HttpMethodType method, string path, string? content = default)
    {
        if (_hostingWorker == null || !Hosting)
        {
            _console.AddWarning("Cannot send request - host not running");
            return "Host not running";
        }

        _console.AddLog($"Sending {method} request to {path}", ConsoleSeverity.Info);
        
        try 
        {
            var response = await _hostingWorker.SendAsync(method, path, content);
            _console.AddSuccess($"Response from {path}: {response.Length} chars");
            return response;
        }
        catch (Exception ex)
        {
            // The worker proxy has already reported a JSException.
            if (ex is not JSException)
                _console.AddError($"The request to {path} failed");
            return $"Error: {ex.Message}";
        }
    }

    private void StartUptimeTimer()
    {
        _uptimeTimer?.Dispose();
        _uptimeTimer = new System.Timers.Timer(1000); // Update every second
        _uptimeTimer.Elapsed += (s, e) =>
        {
            Uptime = DateTime.UtcNow - _startTime;
            OnUptimeChanged?.Invoke(Uptime);
        };
        _uptimeTimer.Start();
    }

    private void StopUptimeTimer()
    {
        if (_uptimeTimer != null)
        {
            _uptimeTimer.Stop();
            _uptimeTimer.Dispose();
            _uptimeTimer = null;
        }
        Uptime = TimeSpan.Zero;
        OnUptimeChanged?.Invoke(Uptime);
    }
}
