using Apollo.Contracts.Compilation;
using Apollo.Contracts.Solutions;

namespace Apollo.Components.Code;

public interface ICompilerWorker
{
    ICompilerWorker OnLogs(Func<IReadOnlyList<CompilerLog>, Task> callback);
    ICompilerWorker OnError(Func<string, Task> callback);
    Task InitializeAsync(CancellationToken cancellationToken = default);
    Task<CompilationReferenceResult> BuildAsync(Solution solution, CancellationToken cancellationToken = default);
    Task<ExecutionResult> ExecuteAsync(CancellationToken cancellationToken = default);
    Task TerminateAsync();
}
