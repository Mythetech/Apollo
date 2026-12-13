using System.Text.Json;
using Apollo.Components.Console;
using Mythetech.Framework.Infrastructure.MessageBus;
using Apollo.Components.NuGet;
using Apollo.Components.Solutions;
using Apollo.Contracts.Analysis;
using Apollo.Contracts.Solutions;
using Apollo.Contracts.Workers;
using OmniSharp.Models.v1.Completion;
using Solution = Apollo.Contracts.Solutions.Solution;

namespace Apollo.Components.Analysis;

public class CodeAnalysisState
{
    private readonly ICodeAnalysisWorkerFactory _workerFactory;
    private readonly CodeAnalysisConsoleService _console;
    private readonly IMessageBus _messageBus;
    private readonly SolutionsState _solutionsState;
    private readonly UserAssemblyStore _userAssemblyStore;
    private readonly NuGetState _nuGetState;
    private readonly INuGetStorageService _nuGetStorageService;
    private bool _disabled;
    
    public event Func<Task>? OnCodeAnalysisStateChanged;
    private bool _workerReady = false;
    private bool _solutionSyncPending = true;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public bool Disabled
    {
        get => _disabled;
        set
        {
            if (_disabled == value) return;
            _disabled = value;
            _ = HandleDisabledChanged();
        }
    }

    private async Task HandleDisabledChanged()
    {
        if (_disabled)
        {
            await TerminateWorkerAsync();
            _console.AddInfo("Code analysis disabled");
        }
        else
        {
            await StartAsync();
            _console.AddInfo("Code analysis enabled");
        }
        await NotifyCodeAnalysisStatusChanged();
    }

    private async Task NotifyCodeAnalysisStatusChanged()
    {
        await (OnCodeAnalysisStateChanged?.Invoke() ?? Task.CompletedTask);
    }

    private ICodeAnalysisWorker? _workerProxy;
    private Task<bool>? _start;
    
    public CodeAnalysisState(
        ICodeAnalysisWorkerFactory workerFactory, 
        CodeAnalysisConsoleService console,
        IMessageBus messageBus, 
        SolutionsState solutionsState,
        UserAssemblyStore userAssemblyStore,
        NuGetState nuGetState,
        INuGetStorageService nuGetStorageService)
    {
        _workerFactory = workerFactory;
        _console = console;
        _messageBus = messageBus;
        _solutionsState = solutionsState;
        _userAssemblyStore = userAssemblyStore;
        _nuGetState = nuGetState;
        _nuGetStorageService = nuGetStorageService;
        
        _userAssemblyStore.OnAssemblyUpdated += HandleUserAssemblyUpdated;
        _solutionsState.SolutionFilesChanged += MarkSolutionSyncPending;
        _solutionsState.ProjectChanged += MarkSolutionSyncPending;
    }

    private void MarkSolutionSyncPending() => _solutionSyncPending = true;

    private async Task EnsureSolutionSyncedAsync()
    {
        if (!_solutionSyncPending || _workerProxy == null || !_solutionsState.HasActiveSolution)
            return;

        // Cleared before awaiting so a change during the send queues another sync.
        _solutionSyncPending = false;

        var activeFile = _solutionsState.ActiveFile;
        var request = new SolutionSyncRequest
        {
            Solution = _solutionsState.Project.ToContract(),
            ActiveDocumentPath = activeFile?.IsCSharp() == true ? activeFile.Uri : null
        };

        try
        {
            await _workerProxy.UpdateSolutionAsync(JsonSerializer.Serialize(request, JsonOptions));
        }
        catch (Exception ex)
        {
            _solutionSyncPending = true;
            _console.AddError("Failed to sync the solution for IntelliSense");
            _console.AddTrace(ex.Message);
        }
    }

    private async Task HandleUserAssemblyUpdated(byte[] assemblyBytes)
    {
        if (!_workerReady || _workerProxy == null) return;
        
        try
        {
            var request = new UserAssemblyUpdateRequest { AssemblyBytes = assemblyBytes };
            await _workerProxy.UpdateUserAssemblyAsync(JsonSerializer.Serialize(request, JsonOptions));
            _console.AddInfo("User assembly updated for intellisense");
        }
        catch (Exception ex)
        {
            _console.AddError($"Failed to update user assembly for intellisense: {ex.Message}");
        }
    }

    public async Task<CompletionResponse?> GetCompletionAsync(string code, string completion)
    {
        if (Disabled || !_workerReady || string.IsNullOrWhiteSpace(code))
            return null;

        await EnsureSolutionSyncedAsync();

        var json = await _workerProxy!.GetCompletionAsync(code, completion);
        if (string.IsNullOrEmpty(json))
            return null;

        try 
        {
            var response = JsonSerializer.Deserialize<ResponsePayload>(json, JsonOptions);

            if (response?.Payload == null)
                return null;
            
            var completionResponse = JsonSerializer.Deserialize<CompletionResponseWrapper>(
                response.Payload.ToString()!, 
                JsonOptions
            );

            return completionResponse?.Payload;
        }
        catch (Exception ex)
        {
            _console.AddError($"Error deserializing completion response: {ex.Message}");
            return null;
        }
    }

    public async Task<List<Diagnostic>> GetDiagnosticsAsync(Solution solution, string uri)
    {
        if (Disabled || !_workerReady || solution == null || _workerProxy == null)
            return [];

        solution.NuGetReferences = await LoadNuGetReferencesAsync();
        
        var request = new DiagnosticRequestWrapper
        {
            Solution = solution,
            Uri = uri,
        };
        
        var json = await _workerProxy.GetDiagnosticsAsync(JsonSerializer.Serialize(request));

        if (string.IsNullOrEmpty(json))
            return [];
        
        var diagnostics = JsonSerializer.Deserialize<DiagnosticsResponseWrapper>(json, JsonOptions)?.Payload;
        
        return diagnostics?.ToList() ?? [];
    }
    
    private async Task<List<NuGetReference>> LoadNuGetReferencesAsync()
    {
        var references = new List<NuGetReference>();
        
        foreach (var package in _nuGetState.InstalledPackages)
        {
            foreach (var assemblyName in package.AssemblyNames)
            {
                var assemblyData = await _nuGetStorageService.GetAssemblyDataAsync(
                    package.Id, 
                    package.Version, 
                    assemblyName);
                    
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

    public async Task UpdateDocumentAsync(string path, string fullContent)
    {
        if (Disabled || !_workerReady || _workerProxy == null) return;

        var request = new DocumentUpdateRequest
        {
            Path = path,
            IsFullContent = true,
            FullContent = fullContent
        };

        try
        {
            await _workerProxy.UpdateDocumentAsync(JsonSerializer.Serialize(request, JsonOptions));
        }
        catch (Exception ex)
        {
            _console.AddError($"Error updating document: {ex.Message}");
        }
    }

    public async Task ApplyTextChangesAsync(string path, List<TextChangeInfo> changes)
    {
        if (Disabled || !_workerReady || _workerProxy == null) return;

        var request = new DocumentUpdateRequest
        {
            Path = path,
            IsFullContent = false,
            Changes = changes
        };

        try
        {
            await _workerProxy.UpdateDocumentAsync(JsonSerializer.Serialize(request, JsonOptions));
        }
        catch (Exception ex)
        {
            _console.AddError($"Error applying text changes: {ex.Message}");
        }
    }

    public async Task SetCurrentDocumentAsync(string path)
    {
        if (Disabled || !_workerReady || _workerProxy == null) return;

        var request = new SetCurrentDocumentRequest { Path = path };

        try
        {
            await _workerProxy.SetCurrentDocumentAsync(JsonSerializer.Serialize(request, JsonOptions));
        }
        catch (Exception ex)
        {
            _console.AddError($"Error setting current document: {ex.Message}");
        }
    }

    public async Task UpdateUserAssemblyAsync(byte[]? assemblyBytes)
    {
        if (Disabled || !_workerReady || _workerProxy == null) return;

        var request = new UserAssemblyUpdateRequest { AssemblyBytes = assemblyBytes };

        try
        {
            await _workerProxy.UpdateUserAssemblyAsync(JsonSerializer.Serialize(request, JsonOptions));
            _console.AddTrace("User assembly reference sent to analysis worker");
        }
        catch (Exception ex)
        {
            _console.AddError($"Error updating user assembly: {ex.Message}");
        }
    }

    public bool IsReady => _workerReady && !Disabled && _workerProxy != null;

    public async Task<QuickInfoResult> RequestQuickInfoAsync(string code, string documentUri, int line, int column)
    {
        if (Disabled || !_workerReady || _workerProxy == null)
            return QuickInfoResult.Empty;

        await EnsureSolutionSyncedAsync();

        var request = new { FileName = documentUri, Line = line, Column = column };

        try
        {
            var json = await _workerProxy.GetQuickInfoAsync(code, JsonSerializer.Serialize(request));
            if (string.IsNullOrEmpty(json))
                return QuickInfoResult.Empty;

            var response = JsonSerializer.Deserialize<ResponsePayload>(json, JsonOptions);

            if (response?.Payload == null)
                return QuickInfoResult.Empty;

            var result = JsonSerializer.Deserialize<QuickInfoResult>(
                response.Payload.ToString()!,
                JsonOptions
            );

            return result ?? QuickInfoResult.Empty;
        }
        catch (Exception ex)
        {
            _console.AddError($"Error requesting quick info: {ex.Message}");
            return QuickInfoResult.Empty;
        }
    }

    public async Task<SignatureHelpResult?> RequestSignatureHelpAsync(string code, string documentUri, int line, int column)
    {
        if (Disabled || !_workerReady || _workerProxy == null)
            return null;

        await EnsureSolutionSyncedAsync();

        var request = new { FileName = documentUri, Line = line, Column = column };

        try
        {
            var json = await _workerProxy.GetSignatureHelpAsync(code, JsonSerializer.Serialize(request));
            if (string.IsNullOrEmpty(json))
                return null;

            var response = JsonSerializer.Deserialize<ResponsePayload>(json, JsonOptions);

            if (response?.Payload == null)
                return null;

            return JsonSerializer.Deserialize<SignatureHelpResult>(
                response.Payload.ToString()!,
                JsonOptions
            );
        }
        catch (Exception ex)
        {
            _console.AddError($"Error requesting signature help: {ex.Message}");
            return null;
        }
    }

    public async Task<SemanticTokensResult> RequestSemanticTokensAsync(
        string documentUri,
        string? razorContent = null,
        CancellationToken cancellationToken = default)
    {
        if (Disabled || !_workerReady || _workerProxy == null)
        {
            _console.AddTrace("Code analysis not ready for semantic tokens");
            return SemanticTokensResult.Empty;
        }

        await EnsureSolutionSyncedAsync();

        var request = new SemanticTokensRequest
        {
            DocumentUri = documentUri,
            RazorContent = razorContent
        };

        try
        {
            var json = await _workerProxy.GetSemanticTokensAsync(JsonSerializer.Serialize(request, JsonOptions));
            if (string.IsNullOrEmpty(json))
            {
                return SemanticTokensResult.Empty;
            }

            var response = JsonSerializer.Deserialize<ResponsePayload>(json, JsonOptions);

            if (response?.Payload == null)
            {
                return SemanticTokensResult.Empty;
            }

            var result = JsonSerializer.Deserialize<SemanticTokensResult>(
                response.Payload.ToString()!,
                JsonOptions
            );

            return result ?? SemanticTokensResult.Empty;
        }
        catch (Exception ex)
        {
            _console.AddError($"Error requesting semantic tokens: {ex.Message}");
            return SemanticTokensResult.Empty;
        }
    }

    public async Task StartAsync()
    {
        if (Disabled)
            return;

        var start = _start ??= StartWorkerAsync();
        if (!await start && _start == start)
            _start = null;
    }

    private async Task<bool> StartWorkerAsync()
    {
        ICodeAnalysisWorker? worker = null;
        try
        {
            worker = await _workerFactory.CreateAsync();
            _workerProxy = worker;
            _solutionSyncPending = true;

            worker.OnError(HandleError);
            worker.OnLogs(HandleLogsAsync);

            await worker.InitializeAsync();
        }
        catch (Exception)
        {
            // A worker that disabling analysis terminated did not fail to start.
            if (worker == null || _workerProxy == worker)
            {
                _console.AddError("Code analysis failed to start");
                await TerminateWorkerAsync();
            }

            await NotifyCodeAnalysisStatusChanged();
            return false;
        }

        _workerReady = true;

        if (_userAssemblyStore.HasAssembly)
        {
            await UpdateUserAssemblyAsync(_userAssemblyStore.CurrentAssembly);
        }

        await NotifyCodeAnalysisStatusChanged();
        return true;
    }
    
    private Task HandleError(string error)
    {
        _console.AddError(error);
        return Task.CompletedTask;
    }

    private Task HandleLogsAsync(IReadOnlyList<LogMessage> logs)
    {
        _console.AddLogs(logs.Select(log => (log.Message, (ConsoleSeverity)log.Severity)).ToList());
        return Task.CompletedTask;
    }
    
    private async Task TerminateWorkerAsync()
    {
        var worker = _workerProxy;
        _workerProxy = null;
        _workerReady = false;
        _start = null;
        if (worker != null)
            await worker.TerminateAsync();
    }
}
