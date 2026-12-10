using Apollo.Contracts.Workers;

namespace Apollo.Components.Analysis;

public interface ICodeAnalysisWorker : IWorkerProxy
{
    Task<string> GetCompletionAsync(string code, string completionRequestString);

    Task<string> GetCompletionResolveAsync(string completionResolveRequestString);

    Task<string> GetSignatureHelpAsync(string code, string signatureHelpRequestString);

    Task<string> GetQuickInfoAsync(string code, string quickInfoRequestString);

    Task<string> GetDiagnosticsAsync(string serializedSolution);
    
    Task<string> UpdateDocumentAsync(string documentUpdateRequest);

    Task<string> UpdateSolutionAsync(string solutionSyncRequest);

    Task<string> SetCurrentDocumentAsync(string setCurrentDocumentRequest);
    
    Task<string> UpdateUserAssemblyAsync(string userAssemblyUpdateRequest);

    Task<string> GetSemanticTokensAsync(string semanticTokensRequest);
}
