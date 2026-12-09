// Runs inside a module web worker: boots the app's own .NET runtime and calls its [JSExport] methods by name.

interface DotnetRuntime {
    setModuleImports(moduleName: string, imports: Record<string, unknown>): void;
    getAssemblyExports(assemblyName: string): Promise<Record<string, unknown>>;
}

interface DotnetModule {
    dotnet: { create(): Promise<DotnetRuntime> };
}

type InitRequest = { type: "init"; dotnetJsUrl: string; assemblyName: string };
type InvokeRequest = { type: "invoke"; requestId: number; method: string; args: unknown[] };
type WorkerRequest = InitRequest | InvokeRequest;
type ExportedMethod = (...args: unknown[]) => unknown;

let exportsRoot: Record<string, unknown> | null = null;
let startupError: string | null = null;

const errorText = (err: unknown): string => (err instanceof Error ? err.message : String(err));

async function initialize({ dotnetJsUrl, assemblyName }: InitRequest): Promise<void> {
    try {
        const { dotnet } = (await import(dotnetJsUrl)) as DotnetModule;
        const runtime = await dotnet.create();
        runtime.setModuleImports("apollo-worker", {
            postEvent: (json: string) => postMessage({ type: "event", payload: json }),
        });
        exportsRoot = await runtime.getAssemblyExports(assemblyName);
        postMessage({ type: "ready" });
    } catch (err) {
        startupError = errorText(err);
        postMessage({ type: "ready", error: startupError });
    }
}

function findExport(method: string): ExportedMethod | undefined {
    const target = method
        .split(".")
        .reduce<unknown>((node, part) => (node as Record<string, unknown> | undefined)?.[part], exportsRoot);
    return typeof target === "function" ? (target as ExportedMethod) : undefined;
}

async function invoke({ requestId, method, args }: InvokeRequest): Promise<void> {
    try {
        if (!exportsRoot) {
            throw new Error(startupError ?? "The worker's .NET runtime is not loaded");
        }
        const exported = findExport(method);
        if (!exported) {
            throw new Error(`Method not found: ${method}`);
        }
        const result = await exported(...args);
        postMessage({ type: "result", requestId, result });
    } catch (err) {
        postMessage({ type: "result", requestId, error: errorText(err) });
    }
}

addEventListener("message", async (e: MessageEvent<WorkerRequest>) => {
    const request = e.data;
    if (request.type === "init") {
        await initialize(request);
    } else {
        await invoke(request);
    }
});

export {};
