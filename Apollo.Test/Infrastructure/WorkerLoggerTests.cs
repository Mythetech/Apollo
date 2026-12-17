using Apollo.Contracts.Workers;
using Apollo.Infrastructure.Workers;
using Microsoft.Extensions.Logging;
using Shouldly;
using Xunit;

namespace Apollo.Test.Infrastructure;

public class WorkerLoggerTests
{
    private readonly List<(string Message, LogSeverity Severity)> _posted = [];
    private readonly ILogger _logger;

    public WorkerLoggerTests()
    {
        _logger = new WorkerLogger((message, severity) => _posted.Add((message, severity)));
    }

    [Theory(DisplayName = "Each log level reaches the page with its matching severity")]
    [InlineData(LogLevel.Trace, LogSeverity.Trace)]
    [InlineData(LogLevel.Debug, LogSeverity.Debug)]
    [InlineData(LogLevel.Information, LogSeverity.Information)]
    [InlineData(LogLevel.Warning, LogSeverity.Warning)]
    [InlineData(LogLevel.Error, LogSeverity.Error)]
    [InlineData(LogLevel.Critical, LogSeverity.Error)]
    public void LogLevel_ReachesThePageWithMatchingSeverity(LogLevel level, LogSeverity expected)
    {
        _logger.Log(level, "message");

        _posted.ShouldBe([("message", expected)]);
    }

    [Fact(DisplayName = "Nothing is sent for the None level")]
    public void NoneLevel_SendsNothing()
    {
        _logger.Log(LogLevel.None, "message");

        _logger.IsEnabled(LogLevel.None).ShouldBeFalse();
        _posted.ShouldBeEmpty();
    }

    [Fact(DisplayName = "A message template is filled in from its arguments")]
    public void MessageTemplate_IsFilledIn()
    {
        _logger.LogInformation("Found {Count} completion items", 3);

        _posted.ShouldBe([("Found 3 completion items", LogSeverity.Information)]);
    }

    [Fact(DisplayName = "A logged exception's message follows the message")]
    public void Exception_MessageFollowsTheMessage()
    {
        _logger.LogError(new InvalidOperationException("boom"), "Run failed");

        _posted.ShouldBe([("Run failed: boom", LogSeverity.Error)]);
    }
}
