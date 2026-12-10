using Apollo.Contracts.Hosting;
using Apollo.Contracts.Workers;
using Shouldly;
using Xunit;

namespace Apollo.Test.Workers;

public class WorkerEventTests
{
    [Fact(DisplayName = "A log event round-trips as a worker event")]
    public void WorkerLog_RoundTripsAsWorkerEvent()
    {
        var timestamp = new DateTimeOffset(2026, 12, 9, 10, 30, 0, TimeSpan.Zero);

        var parsed = WorkerEvent.FromJson(new WorkerLog("hi", LogSeverity.Debug, timestamp).ToJson());

        var log = parsed.ShouldBeOfType<WorkerLog>();
        log.Message.ShouldBe("hi");
        log.Severity.ShouldBe(LogSeverity.Debug);
        log.Timestamp.ShouldBe(timestamp);
    }

    [Fact(DisplayName = "A routes event round-trips its routes")]
    public void RoutesDiscovered_RoundTripsRoutes()
    {
        var route = new RouteInfo("/todos/{id}", HttpMethodType.Get, "Todo");

        var parsed = WorkerEvent.FromJson(new RoutesDiscovered([route]).ToJson());

        parsed.ShouldBeOfType<RoutesDiscovered>().Routes.ShouldHaveSingleItem().ShouldBe(route);
    }
}
