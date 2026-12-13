using Apollo.Components.Console;
using Apollo.Components.Hosting;
using Bunit;
using Microsoft.AspNetCore.Components.Web.Virtualization;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Apollo.Test.Components.Hosting;

public class WebHostOutputTabTests : ApolloBaseTestContext
{
    private readonly WebHostConsoleService _console = new(Substitute.For<IJsApiService>());

    public WebHostOutputTabTests()
    {
        Services.AddSingleton(_console);
        Services.AddSingleton(Substitute.For<IHostingService>());
    }

    [Theory(DisplayName = "The Web Host console follows new output only while auto-scroll is on")]
    [InlineData(true, VirtualizeAnchorMode.End)]
    [InlineData(false, VirtualizeAnchorMode.None)]
    public void Console_FollowsOutput_OnlyWithAutoScroll(bool autoScroll, VirtualizeAnchorMode expected)
    {
        _console.AutoScroll = autoScroll;

        var tab = Render<WebHostOutputTab>();

        tab.FindComponent<Virtualize<ConsoleOutputViewModel>>().Instance.AnchorMode.ShouldBe(expected);
    }
}
