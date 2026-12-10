using Apollo.Components.Code;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace Apollo.Client.Code;

public class CompilerWorkerFactory : ICompilerWorkerFactory
{
    private readonly IJSRuntime _jsRuntime;
    private readonly NavigationManager _navigation;

    public CompilerWorkerFactory(IJSRuntime jsRuntime, NavigationManager navigation)
    {
        _jsRuntime = jsRuntime;
        _navigation = navigation;
    }

    public async Task<ICompilerWorker> CreateAsync()
        => await CompilerWorkerProxy.CreateAsync(_jsRuntime, _navigation.BaseUri);
}
