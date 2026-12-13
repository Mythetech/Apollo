using Apollo.Components.Console;
using Apollo.Components.Hosting;
using MudBlazor;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Apollo.Test.Components.Hosting;

public class WebHostConsoleServiceTests
{
    [Fact(DisplayName = "The Web Host console keeps the most recent 10,000 lines")]
    public void Console_KeepsMostRecentLines()
    {
        var console = new WebHostConsoleService(Substitute.For<IJsApiService>());

        console.AddLogs(Enumerable.Range(0, 10_005).Select(i => ($"line {i}", ConsoleSeverity.Info)).ToList());
        console.AddLog("last", ConsoleSeverity.Info);

        console.Logs.Count.ShouldBe(10_000);
        console.Logs[0].Message.ShouldBe("line 6");
        console.Logs[^1].Message.ShouldBe("last");
    }
}
