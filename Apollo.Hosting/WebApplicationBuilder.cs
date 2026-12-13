using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Microsoft.AspNetCore.Builder;

public class WebApplicationBuilder
{
    private readonly ILogger _logger;
    
    public IServiceCollection Services { get; } = new ServiceCollection();

    internal WebApplicationBuilder(ILogger logger)
    {
        _logger = logger;
        _logger.LogTrace("WebApplicationBuilder constructed");
    }

    public WebApplication Build()
    {
        _logger.LogTrace("Building WebApplication");
        return new WebApplication(_logger);
    }
}