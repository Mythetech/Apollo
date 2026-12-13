using Apollo.Components.Console;
using MudBlazor;

namespace Apollo.Test.Components.Console;

public class TestConsole : BaseConsoleService
{
    public TestConsole(IJsApiService jsApiService) : base(jsApiService)
    {
    }
}

public class DisabledTestConsole : BaseConsoleService
{
    public DisabledTestConsole(IJsApiService jsApiService) : base(jsApiService)
    {
    }

    public override IReadOnlyList<ConsoleSeverity> SupportedSeverities { get; } = [];
}