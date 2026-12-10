using Apollo.Components.Code;
using Apollo.Components.Console;
using Bunit;
using Microsoft.AspNetCore.Components.Web.Virtualization;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Apollo.Test.Components.Code;

public class ConsoleOutputTabTests : ApolloBaseTestContext
{
    private readonly ConsoleOutputService _console;

    public ConsoleOutputTabTests()
    {
        _console = new ConsoleOutputService(JSInterop.JSRuntime, Substitute.For<IJsApiService>());
        Services.AddSingleton(_console);
    }

    [Theory(DisplayName = "The console follows new output only while auto-scroll is on")]
    [InlineData(true, VirtualizeAnchorMode.End)]
    [InlineData(false, VirtualizeAnchorMode.None)]
    public void Console_FollowsOutput_OnlyWithAutoScroll(bool autoScroll, VirtualizeAnchorMode expected)
    {
        _console.AutoScroll = autoScroll;

        var tab = Render<ConsoleOutputTab>();

        tab.FindComponent<Virtualize<ConsoleOutputViewModel>>().Instance.AnchorMode.ShouldBe(expected);
    }
}
