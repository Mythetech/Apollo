using Apollo.Compilation.Worker;
using Apollo.Contracts.Workers;
using Shouldly;
using Xunit;

namespace Apollo.Test.Compilation;

public class RunOutputTests
{
    private readonly List<(string Message, LogSeverity Severity)> _posted = [];

    [Fact(DisplayName = "Lines past the limit are dropped after one truncation warning")]
    public void LinesPastLimit_AreDroppedAfterOneWarning()
    {
        var output = new RunOutput(2, (message, severity) => _posted.Add((message, severity)));

        output.StartRun();
        for (var i = 0; i < 5; i++)
            output.WriteLine($"line {i}");

        _posted.ShouldBe([
            ("line 0", LogSeverity.Information),
            ("line 1", LogSeverity.Information),
            ("Output truncated after 2 lines", LogSeverity.Warning),
        ]);
    }

    [Fact(DisplayName = "Each run starts with the full limit")]
    public void EachRun_StartsWithFullLimit()
    {
        var output = new RunOutput(1, (message, severity) => _posted.Add((message, severity)));

        output.StartRun();
        output.WriteLine("first run");
        output.WriteLine("dropped");
        output.StartRun();
        output.WriteLine("second run");

        _posted.Select(p => p.Message).ShouldBe(["first run", "Output truncated after 1 lines", "second run"]);
    }

    [Fact(DisplayName = "Both console streams count toward one limit")]
    public void ConsoleStreams_ShareOneLimit()
    {
        var output = new RunOutput(1, (message, severity) => _posted.Add((message, severity)));
        var standardOut = new WorkerConsoleWriter(output);
        var standardError = new WorkerConsoleWriter(output);

        output.StartRun();
        standardOut.WriteLine("out");
        standardError.WriteLine("error");

        _posted.Select(p => p.Message).ShouldBe(["out", "Output truncated after 1 lines"]);
    }
}
