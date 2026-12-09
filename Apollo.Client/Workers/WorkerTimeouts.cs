namespace Apollo.Client.Workers;

public static class WorkerTimeouts
{
    public static readonly TimeSpan RuntimeStart = TimeSpan.FromSeconds(60);

    // The first load downloads the reference assemblies the worker compiles against.
    public static readonly TimeSpan Initialize = TimeSpan.FromMinutes(2);

    public static readonly TimeSpan Request = TimeSpan.FromSeconds(30);

    public static readonly TimeSpan None = Timeout.InfiniteTimeSpan;
}
