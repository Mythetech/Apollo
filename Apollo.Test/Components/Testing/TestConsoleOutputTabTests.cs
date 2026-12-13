using Apollo.Components.Console;
using Apollo.Components.Testing;
using Bunit;
using Microsoft.AspNetCore.Components.Web.Virtualization;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace Apollo.Test.Components.Testing;

public class TestConsoleOutputTabTests : ApolloBaseTestContext
{
    public TestConsoleOutputTabTests()
    {
        Services.AddSingleton(new TestConsoleOutputService());
    }

    [Fact(DisplayName = "The test console follows new output")]
    public void Console_FollowsOutput()
    {
        var tab = Render<TestConsoleOutputTab>();

        tab.FindComponent<Virtualize<ConsoleOutputViewModel>>().Instance.AnchorMode.ShouldBe(VirtualizeAnchorMode.End);
    }
}
