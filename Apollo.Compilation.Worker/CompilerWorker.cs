using System.Reflection;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using System.Text.Json;
using Apollo.Contracts.Solutions;
using Apollo.Infrastructure;
using Apollo.Infrastructure.Workers;
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging;
using Solution = Apollo.Contracts.Solutions.Solution;

namespace Apollo.Compilation.Worker;

[SupportedOSPlatform("browser")]
public static partial class CompilerWorker
{
    private static readonly Dictionary<string, Assembly> LoadedNuGetAssemblies = new(StringComparer.OrdinalIgnoreCase);
    private static readonly List<string> ExecutionMessages = [];
    private static readonly RunOutput Output = new(RunOutput.MaxLines, WorkerEvents.Log);
    private static readonly ILogger Logger = new WorkerLogger(WorkerEvents.Log);
    private static MetadataReferenceResourceProvider? _resolver;
    private static byte[]? _assembly;
    private static List<NuGetReference> _nuGetReferences = [];

    private static MetadataReferenceResourceProvider Resolver
        => _resolver ?? throw new InvalidOperationException("The compiler worker is not initialized");

    [JSExport]
    public static Task InitializeAsync(string baseUri)
    {
        Logger.LogDebug("Starting up worker...");
        _resolver = new MetadataReferenceResourceProvider(baseUri);
        AppDomain.CurrentDomain.AssemblyResolve += ResolveNuGetAssembly;
        Console.SetOut(new WorkerConsoleWriter(Output));
        Console.SetError(new WorkerConsoleWriter(Output));
        Logger.LogDebug("Worker ready");
        return Task.CompletedTask;
    }

    [JSExport]
    public static async Task<string> BuildAsync(string solutionJson)
    {
        var solution = JsonSerializer.Deserialize<Solution>(solutionJson)
                       ?? throw new ArgumentException("The solution is empty", nameof(solutionJson));

        var references = new List<MetadataReference>
        {
            await Resolver.GetMetadataReferenceAsync("System.Private.CoreLib.wasm"),
            await Resolver.GetMetadataReferenceAsync("System.Runtime.wasm"),
            await Resolver.GetMetadataReferenceAsync("System.Console.wasm"),
            await Resolver.GetMetadataReferenceAsync("xunit.assert.wasm"),
            await Resolver.GetMetadataReferenceAsync("xunit.core.wasm")
        };

        var isRazorProject = solution.Type == ProjectType.RazorClassLibrary ||
                             solution.Items.Any(i => i.Path.EndsWith(".razor", StringComparison.OrdinalIgnoreCase));

        if (isRazorProject)
            await AddRazorReferencesAsync(references);

        _nuGetReferences = solution.NuGetReferences ?? [];
        foreach (var nuGetReference in _nuGetReferences.Where(r => r.AssemblyData?.Length > 0))
        {
            references.Add(MetadataReference.CreateFromImage(nuGetReference.AssemblyData));
            Logger.LogDebug($"Added NuGet reference: {nuGetReference.AssemblyName}");
        }

        var result = isRazorProject
            ? new RazorCompilationService().Compile(solution, references)
            : new CompilationService().Compile(solution, references);

        _assembly = result.Assembly;
        return JsonSerializer.Serialize(result);
    }

    [JSExport]
    public static string Execute()
    {
        LoadNuGetAssemblies();

        var assembly = Assembly.Load(_assembly ?? throw new InvalidOperationException("There is no build to run"));
        Output.StartRun();
        var result = new CompilationService().Execute(assembly, ExecutionMessages.Add, CancellationToken.None);
        result.Messages = [.. ExecutionMessages];
        ExecutionMessages.Clear();
        return JsonSerializer.Serialize(result);
    }

    private static async Task AddRazorReferencesAsync(List<MetadataReference> references)
    {
        try
        {
            references.Add(await Resolver.GetMetadataReferenceAsync("System.Threading.Tasks.wasm"));
            references.Add(await Resolver.GetMetadataReferenceAsync("System.Collections.wasm"));
            references.Add(await Resolver.GetMetadataReferenceAsync("System.Linq.wasm"));
            references.Add(await Resolver.GetMetadataReferenceAsync("System.ObjectModel.wasm"));
            references.Add(await Resolver.GetMetadataReferenceAsync("System.ComponentModel.wasm"));
            references.Add(await Resolver.GetMetadataReferenceAsync("System.ComponentModel.Primitives.wasm"));
            Logger.LogDebug("Added system references for Razor project");
        }
        catch (Exception ex)
        {
            Logger.LogWarning($"Warning: Could not load system references: {ex.Message}");
        }

        try
        {
            references.Add(await Resolver.GetMetadataReferenceAsync("Microsoft.AspNetCore.Components.wasm"));
            references.Add(await Resolver.GetMetadataReferenceAsync("Microsoft.AspNetCore.Components.Web.wasm"));
            Logger.LogDebug("Added Blazor component references for Razor project");
        }
        catch (Exception ex)
        {
            Logger.LogWarning($"Warning: Could not load Blazor references: {ex.Message}");
        }
    }

    private static void LoadNuGetAssemblies()
    {
        foreach (var nuGetReference in _nuGetReferences.Where(r => r.AssemblyData?.Length > 0))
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
}
