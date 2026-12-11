// Main-thread side of an Apollo worker: starts it and matches each reply to its request by ID.

interface DotNetObject {
    invokeMethodAsync(methodIdentifier: string, ...args: unknown[]): Promise<unknown>;
}

type WorkerReply =
    | { type: "ready"; error?: string }
    | { type: "event"; payload: string }
    | { type: "result"; requestId: number; result?: unknown; error?: string };

interface PendingRequest {
    resolve(value: unknown): void;
    reject(reason: Error): void;
}

// Worker events reach .NET at most this often, so a busy worker cannot make the page re-render per event.
const eventFlushMs = 50;

const workerScript = new URL("./apollo-worker.js", import.meta.url);
const dotnetScript = new URL("../_framework/dotnet.js", import.meta.url);

function withTimeout<T>(promise: Promise<T>, timeoutMs: number, message: string, onTimeout?: () => void): Promise<T> {
    if (timeoutMs <= 0) {
        return promise;
    }
    let timer: ReturnType<typeof setTimeout> | undefined;
    const timeout = new Promise<never>((_, reject) => {
        timer = setTimeout(() => {
            onTimeout?.();
            reject(new Error(message));
        }, timeoutMs);
    });
    return Promise.race([promise, timeout]).finally(() => clearTimeout(timer));
}

class ApolloWorkerClient {
    #worker: Worker | null;
    readonly #events: DotNetObject;
    readonly #pending = new Map<number, PendingRequest>();
    #queuedEvents: string[] = [];
    #flushTimer: ReturnType<typeof setTimeout> | undefined;
    #nextId = 0;
    #onReady: ((error?: string) => void) | null = null;

    private constructor(worker: Worker, events: DotNetObject) {
        this.#worker = worker;
        this.#events = events;
        worker.addEventListener("message", (e: MessageEvent<WorkerReply>) => this.#onMessage(e.data));
        worker.addEventListener("error", (e: ErrorEvent) => this.#onWorkerError(e.message || "Worker error"));
    }

    static async create(events: DotNetObject, assemblyName: string, initTimeoutMs: number): Promise<ApolloWorkerClient> {
        const client = new ApolloWorkerClient(new Worker(workerScript, { type: "module" }), events);
        const ready = new Promise<void>((resolve, reject) => {
            client.#onReady = (error) => (error ? reject(new Error(error)) : resolve());
        });
        // Resolving on the main thread applies the import map, which maps dotnet.js to its fingerprinted name.
        client.#worker?.postMessage({ type: "init", dotnetJsUrl: import.meta.resolve(dotnetScript.href), assemblyName });
        try {
            await withTimeout(ready, initTimeoutMs, "The worker did not start in time");
        } catch (err) {
            client.terminate();
            throw err;
        }
        return client;
    }

    invoke(method: string, args: unknown[], timeoutMs: number): Promise<unknown> {
        const worker = this.#worker;
        if (!worker) {
            return Promise.reject(new Error("Worker terminated"));
        }
        const requestId = ++this.#nextId;
        const result = new Promise<unknown>((resolve, reject) => {
            this.#pending.set(requestId, { resolve, reject });
        });
        worker.postMessage({ type: "invoke", requestId, method, args });
        return withTimeout(result, timeoutMs, `Worker method '${method}' timed out`, () => this.#pending.delete(requestId));
    }

    terminate(): void {
        clearTimeout(this.#flushTimer);
        this.#queuedEvents = [];
        this.#rejectAll("Worker terminated");
        this.#worker?.terminate();
        this.#worker = null;
    }

    #onMessage(reply: WorkerReply): void {
        if (!this.#worker) {
            return;
        }
        if (reply.type === "event") {
            this.#queueEvent(reply.payload);
            return;
        }
        // Events the worker posted before this reply reach .NET first.
        this.#flushEvents();
        switch (reply.type) {
            case "ready":
                this.#onReady?.(reply.error);
                this.#onReady = null;
                break;
            case "result": {
                const request = this.#pending.get(reply.requestId);
                if (!request) {
                    return;
                }
                this.#pending.delete(reply.requestId);
                if (reply.error) {
                    request.reject(new Error(reply.error));
                } else {
                    request.resolve(reply.result);
                }
                break;
            }
        }
    }

    #queueEvent(payload: string): void {
        this.#queuedEvents.push(payload);
        this.#flushTimer ??= setTimeout(() => this.#flushEvents(), eventFlushMs);
    }

    #flushEvents(): void {
        clearTimeout(this.#flushTimer);
        this.#flushTimer = undefined;
        if (this.#queuedEvents.length === 0) {
            return;
        }
        const events = this.#queuedEvents;
        this.#queuedEvents = [];
        this.#events.invokeMethodAsync("OnWorkerEvents", events).catch((err) => console.error(err));
    }

    #onWorkerError(message: string): void {
        this.#onReady?.(message);
        this.#onReady = null;
        this.#rejectAll(message);
    }

    #rejectAll(message: string): void {
        for (const request of this.#pending.values()) {
            request.reject(new Error(message));
        }
        this.#pending.clear();
    }
}

export function create(events: DotNetObject, assemblyName: string, initTimeoutMs: number): Promise<ApolloWorkerClient> {
    return ApolloWorkerClient.create(events, assemblyName, initTimeoutMs);
}
