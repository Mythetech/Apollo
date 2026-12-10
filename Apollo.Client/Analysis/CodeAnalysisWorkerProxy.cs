using Apollo.Client.Workers;
using Apollo.Components.Analysis;
using Apollo.Contracts.Workers;
using Microsoft.JSInterop;

namespace Apollo.Client.Analysis;

public sealed class CodeAnalysisWorkerProxy : ICodeAnalysisWorker
{
    private const string WorkerAssembly = "Apollo.Analysis.Worker";
    private const string Exports = "Apollo.Analysis.Worker.AnalysisWorker.";

    private readonly string _baseUri;
    private WebWorkerClient _worker = null!;
    private Func<LogMessage, Task>? _onLog;
    private Func<string, Task>? _onError;
    private bool _terminated;

    private CodeAnalysisWorkerProxy(string baseUri)
    {
        _baseUri = baseUri;
    }

    internal static async Task<CodeAnalysisWorkerProxy> CreateAsync(IJSRuntime js, string baseUri)
    {
        var proxy = new CodeAnalysisWorkerProxy(baseUri);
        proxy._worker = await WebWorkerClient.CreateAsync(js, WorkerAssembly, proxy.HandleEventsAsync, WorkerTimeouts.RuntimeStart);
        return proxy;
    }

    public void OnLog(Func<LogMessage, Task> callback) => _onLog = callback;

    public void OnError(Func<string, Task> callback) => _onError = callback;

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await _worker.InvokeVoidAsync(Exports + "InitializeAsync", [_baseUri], WorkerTimeouts.Initialize, cancellationToken);
        }
        catch (JSException ex)
        {
            await ReportAsync(ex);
            throw;
        }
    }

    public async Task TerminateAsync()
    {
        _terminated = true;
        await _worker.DisposeAsync();
    }

    public Task<string> GetCompletionAsync(string code, string completionRequestString)
        => InvokeAsync("GetCompletionAsync", code, completionRequestString);

    public Task<string> GetCompletionResolveAsync(string completionResolveRequestString)
        => InvokeAsync("GetCompletionResolveAsync", completionResolveRequestString);

    public Task<string> GetSignatureHelpAsync(string code, string signatureHelpRequestString)
        => InvokeAsync("GetSignatureHelpAsync", code, signatureHelpRequestString);

    public Task<string> GetQuickInfoAsync(string code, string quickInfoRequestString)
        => InvokeAsync("GetQuickInfoAsync", code, quickInfoRequestString);

    public Task<string> GetDiagnosticsAsync(string serializedSolution)
        => InvokeAsync("GetDiagnosticsAsync", serializedSolution);

    public Task<string> UpdateDocumentAsync(string documentUpdateRequest)
        => InvokeAsync("UpdateDocumentAsync", documentUpdateRequest);

    public Task<string> UpdateSolutionAsync(string solutionSyncRequest)
        => InvokeAsync("UpdateSolutionAsync", solutionSyncRequest);

    public Task<string> SetCurrentDocumentAsync(string setCurrentDocumentRequest)
        => InvokeAsync("SetCurrentDocumentAsync", setCurrentDocumentRequest);

    public Task<string> UpdateUserAssemblyAsync(string userAssemblyUpdateRequest)
        => InvokeAsync("UpdateUserAssemblyAsync", userAssemblyUpdateRequest);

    public Task<string> GetSemanticTokensAsync(string semanticTokensRequest)
        => InvokeAsync("GetSemanticTokensAsync", semanticTokensRequest);

    private async Task<string> InvokeAsync(string method, params object?[] args)
    {
        try
        {
            return await _worker.InvokeAsync<string>(Exports + method, args, WorkerTimeouts.Request);
        }
        catch (JSException ex)
        {
            await ReportAsync(ex);
            return string.Empty;
        }
    }

    private async Task ReportAsync(JSException ex)
    {
        if (!_terminated && _onError != null)
            await _onError(ex.Message);
    }

    private async Task HandleEventsAsync(IReadOnlyList<string> events)
    {
        foreach (var json in events)
            await HandleEventAsync(json);
    }

    private async Task HandleEventAsync(string json)
    {
        if (WorkerEvent.FromJson(json) is WorkerLog log && _onLog != null)
            await _onLog(new LogMessage(log.Message, log.Severity, log.Timestamp));
    }
}
