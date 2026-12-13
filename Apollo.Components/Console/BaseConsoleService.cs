using Apollo.Components.Settings;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace Apollo.Components.Console;

public abstract class BaseConsoleService
{
    public IJsApiService JsApiService { get; set; } = default!;

    protected BaseConsoleService(IJsApiService jsApiService)
    {
        JsApiService = jsApiService;
    }

    private readonly List<ConsoleOutputViewModel> _logs = [];
    
    public bool AutoScroll { get; set; } = true;

    // The most lines the console keeps, dropping the oldest; null keeps every line.
    protected virtual int? MaxLogs => null;

    public bool LogEnabledOnly { get; set; } = false;
    public IReadOnlyList<ConsoleOutputViewModel> Logs => _logs.AsReadOnly();
    public event Action<ConsoleOutputViewModel>? OnConsoleOutputReceived;
    public event Action? OnConsoleCleared;
    
    public virtual IReadOnlyList<ConsoleSeverity> SupportedSeverities => [ConsoleSeverity.Debug, ConsoleSeverity.Trace,  ConsoleSeverity.Error, ConsoleSeverity.Warning, ConsoleSeverity.Info, ConsoleSeverity.Success ];

    public virtual IReadOnlyCollection<string> Selected { get; set; } = ["Debug", "Trace", "Information", "Warning", "Error", "Success"];

    public void AddLogs(IReadOnlyList<(string Message, ConsoleSeverity Severity)> entries)
    {
        ConsoleOutputViewModel? last = null;
        foreach (var (message, severity) in entries)
        {
            if (LogEnabledOnly && !Selected.Any(x => !string.IsNullOrWhiteSpace(x) && x.ToConsoleSeverity().Equals(severity)))
                continue;

            last = new ConsoleOutputViewModel
            {
                Timestamp = DateTimeOffset.Now,
                Severity = severity,
                Message = message
            };
            _logs.Add(last);
        }

        if (last == null)
            return;

        if (MaxLogs is { } max && _logs.Count > max)
            _logs.RemoveRange(0, _logs.Count - max);

        OnConsoleOutputReceived?.Invoke(last);
    }
    
    public void AddLog(string message, ConsoleSeverity severity) => AddLogs([(message, severity)]);
    
    public void AddDebug(string message) => AddLog(message, ConsoleSeverity.Debug);
        
    public void AddTrace(string message) => AddLog(message, ConsoleSeverity.Trace);

    public void AddInfo(string message) => AddLog(message, ConsoleSeverity.Info);

    public void AddWarning(string message) => AddLog(message, ConsoleSeverity.Warning);

    public void AddError(string message) => AddLog(message, ConsoleSeverity.Error);

    public void AddSuccess(string message) => AddLog(message, ConsoleSeverity.Success);

    public List<ConsoleOutputViewModel> Filter(IEnumerable<ConsoleOutputViewModel> logs)
    {
        var selectedSeverities = Selected
            .Select(s => Enum.TryParse<ConsoleSeverity>(s, true, out var severity) ? severity : (ConsoleSeverity?)null)
            .Where(severity => severity.HasValue)
            .Select(severity => severity.Value)
            .ToHashSet();

        return logs
            .Where(log => selectedSeverities.Contains(log.Severity))
            .ToList();
    }

    public void ClearConsole()
    {
        _logs.Clear();
        OnConsoleCleared?.Invoke();
    }

    public MudBlazor.Color GetSeverityColor(ConsoleSeverity severity) =>
        severity switch
        {
            ConsoleSeverity.Debug => MudBlazor.Color.Inherit,
            ConsoleSeverity.Trace => MudBlazor.Color.Inherit,
            ConsoleSeverity.Info => MudBlazor.Color.Info,
            ConsoleSeverity.Warning => MudBlazor.Color.Warning,
            ConsoleSeverity.Error => MudBlazor.Color.Error,
            ConsoleSeverity.Success => MudBlazor.Color.Success,
            _ => MudBlazor.Color.Default
        };

    public string LogTextClass(ConsoleSeverity severity) =>
        severity switch
        {
            ConsoleSeverity.Debug => $"mud-text-secondary",
            ConsoleSeverity.Trace => $"apollo-console-trace",
            _ => ""
        };

    public async Task CopyLogsAsync()
    {
        await JsApiService.CopyToClipboardAsync(string.Join(Environment.NewLine, Logs.Select(l => l.Message)));
    }

    public async Task CopyVisibleLogsAsync()
    {
        await JsApiService.CopyToClipboardAsync(string.Join(Environment.NewLine, Filter(Logs).Select(l => l.Message.ToString())));
    }
}