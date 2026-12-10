using Apollo.Analysis;
using Shouldly;
using Xunit;

namespace Apollo.Test.Analysis;

public class DiagnosticsCacheTests
{
    private readonly DiagnosticsCache _cache = new();
    private int _analyses;

    [Fact(DisplayName = "An unchanged file gets the last diagnostics without a new analysis")]
    public async Task UnchangedFile_ReturnsTheLastDiagnostics()
    {
        await _cache.GetOrAnalyzeAsync("Program.cs", "code", Analyze("first"));

        var result = await _cache.GetOrAnalyzeAsync("Program.cs", "code", Analyze("second"));

        result.ShouldBe("first");
        _analyses.ShouldBe(1);
    }

    [Fact(DisplayName = "A request for an unchanged file shares an analysis still running")]
    public async Task UnchangedFile_SharesTheRunningAnalysis()
    {
        var running = new TaskCompletionSource<string>();
        var first = _cache.GetOrAnalyzeAsync("Program.cs", "code", () => running.Task);
        var second = _cache.GetOrAnalyzeAsync("Program.cs", "code", Analyze("second"));

        running.SetResult("first");

        (await first).ShouldBe("first");
        (await second).ShouldBe("first");
        _analyses.ShouldBe(0);
    }

    [Theory(DisplayName = "A changed file is analyzed again")]
    [InlineData("Program.cs", "changed")]
    [InlineData("Other.cs", "code")]
    public async Task ChangedFile_IsAnalyzedAgain(string path, string content)
    {
        await _cache.GetOrAnalyzeAsync("Program.cs", "code", Analyze("first"));

        var result = await _cache.GetOrAnalyzeAsync(path, content, Analyze("second"));

        result.ShouldBe("second");
        _analyses.ShouldBe(2);
    }

    [Fact(DisplayName = "A failed analysis is not reused")]
    public async Task FailedAnalysis_IsNotReused()
    {
        await Should.ThrowAsync<InvalidOperationException>(
            () => _cache.GetOrAnalyzeAsync("Program.cs", "code", () => Task.FromException<string>(new InvalidOperationException())));

        var result = await _cache.GetOrAnalyzeAsync("Program.cs", "code", Analyze("retry"));

        result.ShouldBe("retry");
    }

    private Func<Task<string>> Analyze(string result) => () =>
    {
        _analyses++;
        return Task.FromResult(result);
    };
}
