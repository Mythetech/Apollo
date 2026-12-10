using System.Reflection;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using System.Text.Json;
using Apollo.Contracts.Solutions;
using Apollo.Contracts.Workers;
using Apollo.Infrastructure;
using Apollo.Infrastructure.Workers;
using Microsoft.CodeAnalysis;
using Solution = Apollo.Contracts.Solutions.Solution;

namespace Apollo.Compilation.Worker;

[SupportedOSPlatform("browser")]
public static partial class CompilerWorker
{
    private static readonly Dictionary<string, Assembly> LoadedNuGetAssemblies = new(StringComparer.OrdinalIgnoreCase);
    private static readonly List<string> ExecutionMessages = [];
    private static readonly RunOutput Output = new(RunOutput.MaxLines, WorkerEvents.Log);
    private static MetadataReferenceResourceProvider? _resolver;
    private static byte[]? _assembly;
    private static List<NuGetReference> _nuGetReferences = [];

    private static MetadataReferenceResourceProvider Resolver
        => _resolver ?? throw new InvalidOperationException("The compiler worker is not initialized");

    [JSExport]
    public static Task InitializeAsync(string baseUri)
    {
        LogMessageWriter.Log("Starting up worker...", LogSeverity.Debug);
        _resolver = new MetadataReferenceResourceProvider(baseUri);
        AppDomain.CurrentDomain.AssemblyResolve += ResolveNuGetAssembly;
        Console.SetOut(new WorkerConsoleWriter(Output));
        Console.SetError(new WorkerConsoleWriter(Output));
        LogMessageWriter.Log("Worker ready", LogSeverity.Debug);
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
            LogMessageWriter.Log($"Added NuGet reference: {nuGetReference.AssemblyName}", LogSeverity.Debug);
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
            LogMessageWriter.Log("Added system references for Razor project", LogSeverity.Debug);
        }
        catch (Exception ex)
        {
            LogMessageWriter.Log($"Warning: Could not load system references: {ex.Message}", LogSeverity.Warning);
        }

        try
        {
            references.Add(await Resolver.GetMetadataReferenceAsync("Microsoft.AspNetCore.Components.wasm"));
            references.Add(await Resolver.GetMetadataReferenceAsync("Microsoft.AspNetCore.Components.Web.wasm"));
            LogMessageWriter.Log("Added Blazor component references for Razor project", LogSeverity.Debug);
        }
        catch (Exception ex)
        {
            LogMessageWriter.Log($"Warning: Could not load Blazor references: {ex.Message}", LogSeverity.Warning);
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

                LogMessageWriter.Log($"Loaded NuGet assembly for runtime: {nuGetReference.AssemblyName} ({name})", LogSeverity.Debug);
            }
            catch (Exception ex)
            {
                LogMessageWriter.Log($"Failed to load NuGet assembly {nuGetReference.AssemblyName}: {ex.Message}", LogSeverity.Warning);
            }
        }
    }

    private static Assembly? ResolveNuGetAssembly(object? sender, ResolveEventArgs args)
    {
        var name = new AssemblyName(args.Name).Name;
        LogMessageWriter.Log($"Assembly resolve requested: {name}", LogSeverity.Debug);

        if (!LoadedNuGetAssemblies.TryGetValue(name ?? "", out var assembly))
            return null;

        LogMessageWriter.Log($"Resolved from NuGet cache: {name}", LogSeverity.Debug);
        return assembly;
    }
}
