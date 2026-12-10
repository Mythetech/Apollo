namespace Apollo.Analysis;

// Answers a repeat request for an unchanged file with the same analysis, so a repeat never reads as "no errors".
public sealed class DiagnosticsCache
{
    private string? _path;
    private string? _content;
    private Task<string>? _analysis;

    public Task<string> GetOrAnalyzeAsync(string path, string content, Func<Task<string>> analyze)
    {
        if (_analysis is { IsFaulted: false, IsCanceled: false } && path == _path && content == _content)
            return _analysis;

        var analysis = analyze();
        (_path, _content, _analysis) = (path, content, analysis);
        return analysis;
    }
}
