using System.Reflection;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using System.Text.Json;
using Apollo.Contracts.Solutions;
using Apollo.Infrastructure;
using Apollo.Infrastructure.Workers;
using Microsoft.AspNetCore.Builder;
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging;
using Solution = Apollo.Contracts.Solutions.Solution;

namespace Apollo.Hosting.Worker;

[SupportedOSPlatform("browser")]
public static partial class HostingWorker
{
    private static readonly RunOutput Output = new(RunOutput.MaxLines, WorkerEvents.Log);
    private static readonly ILogger Logger = new WorkerLogger(Output.Log);
    private static readonly Dictionary<string, Assembly> LoadedNuGetAssemblies = new(StringComparer.OrdinalIgnoreCase);
    private static MetadataReferenceResourceProvider? _resolver;

    private static MetadataReferenceResourceProvider Resolver
        => _resolver ?? throw new InvalidOperationException("The hosting worker is not initialized");

    [JSExport]
    public static Task InitializeAsync(string baseUri)
    {
        Logger.LogDebug("Starting up hosting worker...");
        _resolver = new MetadataReferenceResourceProvider(baseUri);
        AppDomain.CurrentDomain.AssemblyResolve += ResolveNuGetAssembly;
        Console.SetOut(new HostingConsoleWriter(ExecutionLogCallback));
        Console.SetError(new HostingConsoleWriter(ExecutionLogCallback));
        Logger.LogDebug("Hosting worker ready");
        return Task.CompletedTask;
    }

    [JSExport]
    public static async Task RunAsync(string solutionJson)
    {
        Output.StartRun();
        var solution = JsonSerializer.Deserialize<Solution>(solutionJson)
                       ?? throw new ArgumentException("The solution is empty", nameof(solutionJson));

        var references = new List<MetadataReference>
        {
            await Resolver.GetMetadataReferenceAsync("System.Private.CoreLib.wasm"),
            await Resolver.GetMetadataReferenceAsync("System.Runtime.wasm"),
            await Resolver.GetMetadataReferenceAsync("System.Console.wasm"),
            await Resolver.GetMetadataReferenceAsync("System.Linq.wasm"),
            await Resolver.GetMetadataReferenceAsync("System.Collections.wasm"),
            await Resolver.GetMetadataReferenceAsync("System.Text.Json.wasm"),
            await Resolver.GetMetadataReferenceAsync("xunit.assert.wasm"),
            await Resolver.GetMetadataReferenceAsync("xunit.core.wasm"),
            await Resolver.GetMetadataReferenceAsync("Apollo.Hosting.wasm"),
            await Resolver.GetMetadataReferenceAsync("Microsoft.Extensions.DependencyInjection.Abstractions.wasm"),
        };

        var nuGetReferences = solution.NuGetReferences ?? [];
        foreach (var nuGetReference in nuGetReferences.Where(r => r.AssemblyData?.Length > 0))
        {
            references.Add(MetadataReference.CreateFromImage(nuGetReference.AssemblyData!));
            Logger.LogDebug($"Added NuGet reference: {nuGetReference.AssemblyName}");
        }

        var service = new HostingCompilationService();
        Logger.LogTrace("Compiling solution " + solution.Name);
        if (solution.Type != ProjectType.WebApi)
            Logger.LogWarning("Solution is not identified as a web api project: " + solution.Type);

        Logger.LogTrace($"Compiling code:\n{solution.Items.First().Content}");
        var result = service.Compile(solution.Items.First().Content, references);
        Logger.LogTrace("Compiled solution " + result.Success + " " + result.Assembly?.FullName);

        foreach (var diagnostic in result.Diagnostics ?? [])
            Logger.LogInformation(diagnostic);

        LoadNuGetAssemblies(nuGetReferences);

        var assembly = result.Assembly;
        Logger.LogTrace("Loaded assembly: " + assembly?.FullName);
        try
        {
            service.Execute(assembly!, ExecutionLogCallback, WorkerEvents.Post, CancellationToken.None);
        }
        catch (Exception ex)
        {
            Logger.LogError(ex.Message);
        }
    }

    [JSExport]
    public static string HandleRequest(string routeRequestJson)
    {
        Output.StartRun();
        Logger.LogDebug($"Route message payload: {routeRequestJson}");
        var request = JsonSerializer.Deserialize<RouteRequest>(routeRequestJson)
                      ?? throw new ArgumentException("The route request is empty", nameof(routeRequestJson));
        return JsonSerializer.Serialize(Respond(request));
    }

    [JSExport]
    public static async Task StopAsync()
    {
        await WebApplication.CurrentCancellationToken.CancelAsync();
        WebApplication.Current = null!;
    }

    private static RouteResponse Respond(RouteRequest request)
    {
        if (WebApplication.Current == null)
        {
            Logger.LogError("WebApplication.Current is null - API not running");
            return new RouteResponse("API not running", 503);
        }

        try
        {
            return new RouteResponse(WebApplication.Current.HandleRequest(request.Route, request.Content, request.Method));
        }
        catch (Exception ex)
        {
            Logger.LogError($"Error handling route: {ex.Message}");
            return new RouteResponse(ex.Message, 500);
        }
    }

    private static void LoadNuGetAssemblies(List<NuGetReference> nuGetReferences)
    {
        foreach (var nuGetReference in nuGetReferences.Where(r => r.AssemblyData?.Length > 0))
        {
            try
            {
                var loaded = Assembly.Load(nuGetReference.AssemblyData!);
                var name = loaded.GetName().Name;
                if (!string.IsNullOrEmpty(name))
                    LoadedNuGetAssemblies[name] = loaded;

                Logger.LogDebug($"Loaded NuGet assembly for runtime: {nuGetReference.AssemblyName} ({name})");
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"Failed to load NuGet assembly {nuGetReference.AssemblyName}: {ex.Message}");
            }
        }
    }

    private static Assembly? ResolveNuGetAssembly(object? sender, ResolveEventArgs args)
    {
        var name = new AssemblyName(args.Name).Name;
        Logger.LogDebug($"Assembly resolve requested: {name}");

        if (!LoadedNuGetAssemblies.TryGetValue(name ?? "", out var assembly))
            return null;

        Logger.LogDebug($"Resolved from NuGet cache: {name}");
        return assembly;
    }

    private static void ExecutionLogCallback(string message)
    {
        if (message.Contains("[Trace]"))
            Logger.LogTrace(message.Replace("[Trace]", "").Trim());
        else if (message.Contains("[Error]"))
            Logger.LogError(message.Replace("[Error]", "").Trim());
        else if (message.Contains("[Debug]"))
            Logger.LogDebug(message.Replace("[Debug]", "").Trim());
        else if (message.Contains("[Warning]"))
            Logger.LogWarning(message.Replace("[Warning]", "").Trim());
        else
            Logger.LogInformation(message.Trim());
    }
}
