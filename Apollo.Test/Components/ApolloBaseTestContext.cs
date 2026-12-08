using Bunit;
using Xunit;

namespace Apollo.Test.Components;

public abstract class ApolloBaseTestContext : BunitContext, IAsyncLifetime
{
    protected ApolloBaseTestContext()
    {
        this.AddDefaultTestServices();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    // MudBlazor's PopoverService is only IAsyncDisposable, so the container must be disposed asynchronously.
    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync();
}
