using Apollo.Components.Hosting;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace Apollo.Client.Hosting;

public class HostingWorkerFactory : IHostingWorkerFactory
{
    private readonly IJSRuntime _jsRuntime;
    private readonly NavigationManager _navigation;

    public HostingWorkerFactory(IJSRuntime jsRuntime, NavigationManager navigation)
    {
        _jsRuntime = jsRuntime;
        _navigation = navigation;
    }

    public async Task<IHostingWorker> CreateAsync(CancellationToken cancellationToken)
        => await HostingWorkerProxy.CreateAsync(_jsRuntime, _navigation.BaseUri);
}
