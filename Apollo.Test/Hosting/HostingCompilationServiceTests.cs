using Apollo.Hosting;
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Shouldly;
using Xunit;

namespace Apollo.Test.Hosting;

public class HostingCompilationServiceTests
{
    private static readonly string[] ReferenceNames =
    [
        "System.Private.CoreLib", "System.Runtime", "System.Console", "System.Linq", "System.Collections",
        "System.Text.Json", "Apollo.Hosting", "Microsoft.Extensions.DependencyInjection.Abstractions"
    ];

    [Fact(DisplayName = "An app that throws on start is logged as an error")]
    public void ThrowingApp_IsLoggedAsError()
    {
        var service = new HostingCompilationService();
        var result = service.Compile("throw new System.InvalidOperationException(\"boom\");", References());
        result.Success.ShouldBeTrue(string.Join(Environment.NewLine, result.Diagnostics ?? []));
        var logger = new FakeLogger();

        service.Execute(result.Assembly!, logger, _ => { }, CancellationToken.None);

        logger.Collector.GetSnapshot()
            .ShouldContain(log => log.Level == LogLevel.Error && log.Message == "Execution error: InvalidOperationException: boom");
    }

    private static IEnumerable<MetadataReference> References()
        => ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Where(path => ReferenceNames.Contains(Path.GetFileNameWithoutExtension(path)))
            .Select(path => MetadataReference.CreateFromFile(path));
}
