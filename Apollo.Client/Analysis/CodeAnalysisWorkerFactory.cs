using Apollo.Components.Analysis;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace Apollo.Client.Analysis;

public class CodeAnalysisWorkerFactory : ICodeAnalysisWorkerFactory
{
    private readonly IJSRuntime _jsRuntime;
    private readonly NavigationManager _navigation;

    public CodeAnalysisWorkerFactory(IJSRuntime jsRuntime, NavigationManager navigation)
    {
        _jsRuntime = jsRuntime;
        _navigation = navigation;
    }

    public async Task<ICodeAnalysisWorker> CreateAsync()
        => await CodeAnalysisWorkerProxy.CreateAsync(_jsRuntime, _navigation.BaseUri);
}
