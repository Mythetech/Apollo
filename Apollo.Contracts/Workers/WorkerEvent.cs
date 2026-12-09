using System.Text.Json;
using Apollo.Contracts.Hosting;

namespace Apollo.Contracts.Workers;

public closed record WorkerEvent
{
    public static JsonSerializerOptions JsonOptions { get; } = new() { InferClosedTypePolymorphism = true };

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    public static WorkerEvent? FromJson(string json) => JsonSerializer.Deserialize<WorkerEvent>(json, JsonOptions);
}

public record WorkerLog(string Message, LogSeverity Severity, DateTimeOffset Timestamp) : WorkerEvent;

public record RoutesDiscovered(IReadOnlyList<RouteInfo> Routes) : WorkerEvent;
