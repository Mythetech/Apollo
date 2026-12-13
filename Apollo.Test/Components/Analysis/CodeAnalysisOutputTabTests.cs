using Apollo.Components.Analysis;
using Apollo.Components.Console;
using Apollo.Components.Hosting;
using Apollo.Components.NuGet;
using Apollo.Components.Solutions;
using Apollo.Components.Solutions.Services;
using Bunit;
using Microsoft.AspNetCore.Components.Web.Virtualization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MudBlazor;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Apollo.Test.Components.Analysis;

public class CodeAnalysisOutputTabTests : ApolloBaseTestContext
{
    private readonly CodeAnalysisConsoleService _console = new(Substitute.For<IJsApiService>());

    public CodeAnalysisOutputTabTests()
    {
        var factory = Substitute.For<ICodeAnalysisWorkerFactory>();
        factory.CreateAsync().Returns(Substitute.For<ICodeAnalysisWorker>());
        var storage = Substitute.For<INuGetStorageService>();
        Services.AddSingleton(_console);
        Services.AddSingleton(new CodeAnalysisState(
            factory,
            _console,
            new TestMessageBus(),
            new SolutionsState(null!, new TestMessageBus(), Substitute.For<ISolutionSaveService>(), Substitute.For<IHostingService>()),
            new UserAssemblyStore(),
            new NuGetState(Substitute.For<INuGetService>(), storage, NullLogger<NuGetState>.Instance),
            storage));
    }

    [Theory(DisplayName = "The analysis console follows new output only while auto-scroll is on")]
    [InlineData(true, VirtualizeAnchorMode.End)]
    [InlineData(false, VirtualizeAnchorMode.None)]
    public void Console_FollowsOutput_OnlyWithAutoScroll(bool autoScroll, VirtualizeAnchorMode expected)
    {
        _console.AutoScroll = autoScroll;

        var tab = Render<CodeAnalysisOutputTab>();

        tab.FindComponent<Virtualize<ConsoleOutputViewModel>>().Instance.AnchorMode.ShouldBe(expected);
    }
}
