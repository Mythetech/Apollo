using System.Runtime.InteropServices.JavaScript;
using System.Text;
using System.Text.Json;
using Apollo.Contracts.Analysis;
using Apollo.Contracts.Solutions;
using Apollo.Infrastructure;
using Apollo.Infrastructure.Workers;

namespace Apollo.Analysis.Worker;

public static partial class AnalysisWorker
{
    private static readonly AnalysisLogger Logger = new();
    private static MonacoService? _monacoService;
    private static string _currentFileUri = string.Empty;
    private static string _currentContent = string.Empty;

    private static MonacoService Monaco
        => _monacoService ?? throw new InvalidOperationException("The analysis worker is not initialized");

    [JSExport]
    public static async Task InitializeAsync(string baseUri)
    {
        Logger.LogDebug($"Starting up analysis worker with base URI: {baseUri}");
        var service = new MonacoService(new MetadataReferenceResourceProvider(baseUri), Logger);
        await service.Init("");
        _monacoService = service;
        Logger.LogDebug("Analysis worker ready");
    }

    [JSExport]
    public static async Task<string> GetCompletionAsync(string code, string request)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentNullException.ThrowIfNull(request);
        return Text(await Monaco.GetCompletionAsync(code, request));
    }

    [JSExport]
    public static async Task<string> GetCompletionResolveAsync(string request)
        => Text(await Monaco.GetCompletionResolveAsync(request));

    [JSExport]
    public static async Task<string> GetQuickInfoAsync(string code, string request)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentNullException.ThrowIfNull(request);
        return Text(await Monaco.GetQuickInfoAsync(code, request));
    }

    [JSExport]
    public static async Task<string> GetSignatureHelpAsync(string code, string request)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentNullException.ThrowIfNull(request);
        return Text(await Monaco.GetSignatureHelpAsync(code, request));
    }

    [JSExport]
    public static async Task<string> GetDiagnosticsAsync(string requestJson)
    {
        try
        {
            Logger.LogDebug($"Received payload: {requestJson}");

            var request = JsonSerializer.Deserialize<DiagnosticRequestWrapper>(requestJson);
            if (request?.Solution == null)
            {
                Logger.LogTrace("Failed to deserialize solution");
                return string.Empty;
            }

            var solution = new Solution
            {
                Name = request.Solution.Name,
                Items = request.Solution.Items.Select(item => new SolutionItem { Path = item.Path, Content = item.Content }).ToList(),
                NuGetReferences = request.Solution.NuGetReferences
            };

            var currentFile = solution.Items.FirstOrDefault(i => i.Path == request.Uri);

            Logger.LogDebug($"Received solution with {solution.Items.Count} files");
            foreach (var item in solution.Items)
            {
                Logger.LogDebug($"File: {item.Path}");
                Logger.LogDebug($"Content: {item.Content}");
            }

            if (currentFile?.Path == _currentFileUri && currentFile?.Content == _currentContent)
                return string.Empty;

            _currentFileUri = currentFile?.Path ?? string.Empty;
            _currentContent = currentFile?.Content ?? string.Empty;

            Logger.LogTrace($"Analyzing file {_currentFileUri}");
            return Text(await Monaco.GetDiagnosticsAsync(_currentFileUri, solution));
        }
        catch (Exception ex)
        {
            Logger.LogTrace($"Error processing diagnostics: {ex.Message}");
            throw;
        }
    }

    [JSExport]
    public static async Task<string> UpdateDocumentAsync(string request)
        => await TraceFailuresAsync("Error updating document", () => Monaco.HandleDocumentUpdateAsync(request));

    [JSExport]
    public static async Task<string> UpdateSolutionAsync(string request)
        => await TraceFailuresAsync("Error syncing solution", () => Monaco.HandleSolutionSyncAsync(request));

    [JSExport]
    public static async Task<string> SetCurrentDocumentAsync(string request)
        => await TraceFailuresAsync("Error setting current document", () => Monaco.HandleSetCurrentDocumentAsync(request));

    [JSExport]
    public static async Task<string> UpdateUserAssemblyAsync(string request)
    {
        Logger.LogDebug("Received user assembly update request");
        var result = await TraceFailuresAsync("Error updating user assembly", () => Monaco.HandleUserAssemblyUpdateAsync(request));
        if (result.Length > 0)
            Logger.LogDebug("User assembly reference updated for intellisense");
        return result;
    }

    [JSExport]
    public static async Task<string> GetSemanticTokensAsync(string request)
    {
        Logger.LogDebug("Received semantic tokens request");
        var result = await TraceFailuresAsync("Error getting semantic tokens", () => Monaco.GetSemanticTokensAsync(request));
        if (result.Length > 0)
            Logger.LogDebug("Semantic tokens response sent");
        return result;
    }

    // These requests only keep the workspace in step, so a failure is traced rather than reported as an error.
    private static async Task<string> TraceFailuresAsync(string failure, Func<Task<byte[]>> request)
    {
        try
        {
            return Text(await request());
        }
        catch (Exception ex)
        {
            Logger.LogTrace($"{failure}: {ex.Message}");
            return string.Empty;
        }
    }

    private static string Text(byte[] utf8Json) => Encoding.UTF8.GetString(utf8Json);
}
