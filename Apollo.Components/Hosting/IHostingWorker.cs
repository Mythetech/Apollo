using Apollo.Contracts.Hosting;
using Apollo.Contracts.Workers;

namespace Apollo.Components.Hosting;

public interface IHostingWorker : IWorkerProxy
{
    public Task RunAsync(string solutionJson);

    public Task<string> SendAsync(HttpMethodType method, string path, string? body = default);

    public Task StopAsync(CancellationToken cancellationToken = default);

    public void OnRoutesDiscovered(Func<IReadOnlyList<RouteInfo>, Task> callback);
}
