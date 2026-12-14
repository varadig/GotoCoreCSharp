# GotoCore for Unity

A lightweight, message-driven **MVC framework for Unity**, with optional **[VContainer](https://github.com/hadashiA/VContainer)** dependency injection.

GotoCore started in 2017 as my own cross-language application framework (C#, TypeScript, Swift, ActionScript 3, Java, PHP, Python) built around named services and notifications. Version 2 keeps the idea (views send intents, commands and controllers do the work, models notify views) and rebuilds it for modern Unity: typed messages instead of string keys and parameter dictionaries, constructor injection instead of singletons, and a pure C# core that is easy to unit test.

```mermaid
flowchart LR
    View["View (MonoBehaviour)"] -- "Publish(intent)" --> Bus[(Message bus)]
    Bus -- message --> Command
    Bus -- message --> Controller
    Command -- updates --> Model
    Controller -- updates / reacts --> Model
    Controller -- "Publish(event)" --> Bus
    Model -- "ObservableProperty changes" --> View
```

| Piece | Type | Role |
|---|---|---|
| **Message** | plain struct | an intent (`BuyRequested`) or an event (`LevelCompleted`). Messages that cross the network follow the wire rules below |
| **Message bus** | `IPublisher` / `ISubscriber` | typed, synchronous publish/subscribe |
| **Command** | `ICommand<TMessage>` | short-lived unit of work, created for every message |
| **Model** | plain class with `ObservableProperty<T>` | state and rules, no Unity, no messaging |
| **Controller** | `ControllerBase` | long-lived logic: reacts to messages and model changes, talks to services |
| **View** | `ViewBase : MonoBehaviour` | renders models, publishes intents; disposes its subscriptions on destroy |
| **Services** | `IAppContext`, `ILog`, `IFileStorage` | typed settings, logging with sinks, safe file access |

## Installation

Requires Unity **6000.3** or newer.

1. *(Optional, recommended)* install VContainer, e.g. via Package Manager → *Add package from git URL*:
   `https://github.com/hadashiA/VContainer.git?path=VContainer/Assets/VContainer`
2. Add GotoCore the same way:
   `https://github.com/varadig/GotoCoreCSharp.git`

The VContainer integration (`GotoCore.VContainer` assembly) compiles only when VContainer is installed, so the core works without it.

## Quick start with VContainer

```csharp
// Messages
public readonly struct IncrementRequested { public IncrementRequested(int amount) => Amount = amount; public int Amount { get; } }

// Model
public sealed class CounterModel
{
    private readonly ObservableProperty<int> _count = new ObservableProperty<int>(0);
    public IReadOnlyObservableProperty<int> Count => _count;
    public void Set(int value) => _count.Value = Math.Max(0, value);
}

// Command: a new instance per message, dependencies injected
public sealed class IncrementCommand : ICommand<IncrementRequested>
{
    private readonly CounterModel _model;
    public IncrementCommand(CounterModel model) => _model = model;
    public void Execute(IncrementRequested m) => _model.Set(_model.Count.Value + m.Amount);
}

// View
public sealed class CounterView : ViewBase
{
    [SerializeField] private Button button;
    [SerializeField] private Text label;

    [Inject]
    public void Construct(IPublisher publisher, CounterModel model)
    {
        button.onClick.AddListener(() => publisher.Publish(new IncrementRequested(1)));
        Track(model.Count.Subscribe(v => label.text = v.ToString()));
    }
}

// Composition root
public sealed class GameLifetimeScope : GotoCoreLifetimeScope
{
    protected override void ConfigureScope(IContainerBuilder builder)
    {
        builder.Register<CounterModel>(Lifetime.Singleton);
        builder.RegisterCommand<IncrementRequested, IncrementCommand>();
        builder.RegisterController<CounterController>();   // ControllerBase subclass, Initialize() called after build
        builder.RegisterComponentInHierarchy<CounterView>();
    }
}
```

`GotoCoreLifetimeScope` registers the message bus (`IMessageBus`, `IPublisher`, `ISubscriber`), `IAppContext` and `ILog` (with a Unity console sink). If you prefer your own scope class, call `builder.RegisterGotoCore(o => o.AddLogSink(new UnityLogSink()))` in a regular `LifetimeScope`. Register GotoCore once in the root scope; child scopes then share the same bus.

The complete example (model, two commands, a controller that saves to disk and publishes milestones, a uGUI view) is in **Package Manager → GotoCore → Samples → Counter**. To try it: import the sample, create a Canvas with two Buttons and two Texts, add `CounterView` and assign them, then add `CounterLifetimeScope` to an empty GameObject and press Play.

## Without a DI container

Everything in the core is plain C#:

```csharp
var bus = new MessageBus();
var model = new CounterModel();
var commands = new CommandMap(bus, type => new IncrementCommand(model))
    .Map<IncrementRequested, IncrementCommand>();

bus.Publish(new IncrementRequested(5));   // model.Count.Value == 5
commands.Dispose();
```

## Services

```csharp
// Typed settings, injected as IAppContext
public static class Keys { public static readonly ContextKey<string> ServerUrl = new ContextKey<string>("server.url"); }
context.Set(Keys.ServerUrl, "https://api.example.com");
string url = context.Get(Keys.ServerUrl);

// Logging: entries go to every sink (UnityLogSink, FileLogSink, MemoryLogSink, or your own ILogSink)
var log = injectedLog.ForCategory(nameof(ShopController));
log.Info("Purchase completed");

// File storage rooted at persistentDataPath; atomic writes, paths cannot escape the root
IFileStorage saves = UnityStorage.Persistent("saves");
saves.WriteText("slot1.json", json);
```

## Migrating from GotoCore 1.x

| 1.x | 2.x |
|---|---|
| `CoreServiceContainer.GetInstance()`, `Sc.RegisterService("name", fn)` | constructor injection (VContainer) |
| `Sc.GetService("name").AddParam(k, v).Execute()` | `publisher.Publish(new SomethingRequested(...))` + `ICommand<T>` |
| `CoreNotification` / `CoreListener` with string names | typed messages on `IPublisher` / `ISubscriber` |
| `CreateCallBack(group)` / callback groups | `ISubscriber.Subscribe<T>` or `ObservableProperty<T>.Subscribe` |
| `CoreContext.GetInstance().GetParam("key")` | `IAppContext.Get(ContextKey<T>)` |
| `CoreLogger` + `CoreLoggerDebug` / `CoreLoggerFile` / `CoreLoggerServer` | `ILog` + `UnityLogSink` / `FileLogSink` / custom `ILogSink` |
| `CoreFilesystem` services | `IFileStorage` (`FileStorage`, `UnityStorage.Persistent`) |
| `CoreGame` (XNA / MonoGame) | `GotoCoreLifetimeScope` + controllers |

The 1.x source is kept under the git tag `legacy-2017`.

## Requests and remote servers

A request is a call that returns a value. Each request/response pair is a **route**, declared once in code that the client and the server share:

```csharp
public static class BonsaiRoutes
{
    // Served over the wire. idempotent: the server runs the handler at most once per requestId.
    public static readonly RemoteRoute<GrantItemRequest, GrantItemResult> GrantItem =
        new RemoteRoute<GrantItemRequest, GrantItemResult>("bonsai.grant-item.v1", idempotent: true);

    // Stays in this process. Never serialized, never sent to a server.
    public static readonly LocalRoute<ChatMessage, Ack> Deliver =
        new LocalRoute<ChatMessage, Ack>("chat.deliver");
}
```

The route name is the wire identity. Renaming it is a protocol change, so names are explicit and never derived from type names.

**Server.** Register handlers at startup, freeze the router, and pass each incoming envelope to `HandleAsync`:

```csharp
var router = new RequestRouter(log, serializer, idempotencyStore);
router.Respond(BonsaiRoutes.GrantItem, async (req, ctx, ct) =>
{
    // ctx.CallerId is set by the server host from the authenticated connection; clients cannot set it.
    // ctx.Services is the per-request scope (ASP.NET's RequestServices): resolve scoped dependencies here.
    var inventory = ctx.Services.GetRequiredService<Inventory>();
    if (!inventory.Grant(ctx.CallerId, req.ItemId, req.Amount))
        throw new RequestRejectedException("sold_out", "Sold out.");   // sent to the client as-is
    return new GrantItemResult { ItemId = req.ItemId, Total = inventory.Count(ctx.CallerId, req.ItemId) };
});
router.Freeze();

// In the HTTP endpoint (see Samples~/ClientServer/Server):
var reply = await router.HandleAsync(envelope, new ServerCallInfo(callerId, http.RequestServices), ct);
```

Handlers without a context still work: `router.Respond(route, async (req, ct) => ...)`.

**Client.** The same call works in-process and over the network:

```csharp
var requester = new RemoteRequester(transport, serializer, timeout: TimeSpan.FromSeconds(10));
var requestId = Guid.NewGuid().ToString();   // keep it for retries of the same call
try
{
    var result = await requester.Request(BonsaiRoutes.GrantItem, new GrantItemRequest { ItemId = "sword", Amount = 1 }, ct, requestId);
}
catch (RequestRejectedException e)  // the server said no: e.Code, e.Message. Do not retry (except "in_progress").
{
}
catch (RequestNoReplyException)     // no answer: retry with the SAME requestId on idempotent routes.
{
}
```

For offline play, use a `RequestRouter` in-process; pass `localCallerId` (e.g. the local player's id) so handlers that read `ctx.CallerId` work offline too. `RemoteRoute` calls then take the same path as a network call (serialized request and response), so a serialization problem shows up offline too. `LocalRoute` calls skip serialization.

### Errors

| Exception | Meaning | Retry? |
|---|---|---|
| `RequestRejectedException` (`Code`, `Message`) | The server answered and refused: a handler threw it, or the router refused the envelope | No, except `in_progress` |
| `RequestNoReplyException` | No answer: transport failure, timeout, or the server went away. The call may or may not have run | Yes, with the same `requestId` on idempotent routes |

Unexpected handler exceptions reach the client as code `internal` with the generic message "Internal server error."; the real exception goes to the server log. Framework codes: `protocol_version_mismatch`, `missing_request_id`, `in_progress`, `request_id_reused`, `not_found`, `bad_request`, `internal`.

### Idempotency

An idempotent route runs its handler at most once per caller and `requestId`. The key is (caller, route, request id), so one player's id never returns another player's response. The store (`IIdempotencyStore`) is the application's; `InMemoryIdempotencyStore` is for tests and single-server setups.

- A **success** or a deliberate `RequestRejectedException` is stored, and a retry gets the same answer.
- A **reused id with a different payload** is refused with `request_id_reused`. The store keeps a hash of the payload.
- A **call still running** answers `in_progress`. This is the one rejection a client may retry later.
- A **cancelled call** or an **unexpected exception** releases the key, so a retry runs the handler again. The exception is not stored.
- A run that never reports back keeps its key until the **lease** expires. The lease must be longer than the longest handler run.

A released run may have partly executed. Idempotent handlers must therefore be safe to run again, or pass the request id to the systems they call so that those can deduplicate.

### Serialization

Messages that cross the wire must:

- be `[Serializable]` structs or classes,
- have **public, non-readonly fields** (not properties),
- have a parameterless constructor (structs have one implicitly).

```csharp
[Serializable]
public struct GrantItemRequest { public string ItemId; public int Amount; }
```

The rule exists because `System.Text.Json` drops get-only properties silently: a `readonly struct` with `{ get; }` properties round-trips to default values, with no error. Newtonsoft.Json handles both styles. The field style is meant for `JsonUtility` too, but that is not tested in this repository yet. `SerializerConformance.VerifyRoundTrip(serializer, sample)` checks a message type, and the server tests run it for the envelopes. Run it for every message type at startup. Use `System.Text.Json` with `JsonSerializerOptions { IncludeFields = true }`.

The core ships no JSON library. The sample (`Samples~/ClientServer`) shows an ASP.NET host, a `System.Text.Json` serializer and a `UnityWebRequest` transport.

### Compiling for the server

`Server~/GotoCore.Core.csproj` compiles `Runtime/Core` as `netstandard2.1` for .NET projects. The folder ends in `~`, so Unity ignores it entirely, and build output goes outside the package (`Server~/Directory.Build.props`).

## Async commands

`IAsyncCommand<TMessage>` is the asynchronous counterpart of `ICommand<TMessage>`. `Publish` does not wait for it; the command runs with a `CancellationToken` that is cancelled when the map is disposed. Exceptions are reported to an error handler, because they cannot be rethrown to the publisher.

```csharp
public sealed class SaveCommand : IAsyncCommand<SaveRequested>
{
    public async Task ExecuteAsync(SaveRequested m, CancellationToken ct) => await uploader.UploadAsync(m.Json, ct);   // any Task-returning work
}

builder.RegisterAsyncCommand<SaveRequested, SaveCommand>();   // errors are logged through ILog
// or without a container:
new CommandMap(bus, factory, log).MapAsync<SaveRequested, SaveCommand>();   // log: an ILog, required for MapAsync
```

Commands for the same message run concurrently; no ordering is guaranteed between them.

## Async design

GotoCore uses `Task` for all asynchronous work. No custom promise system is planned:

- `Task` is awaitable, supports `CancellationToken`, and works with the Unity main-thread `SynchronizationContext`.
- A second async model would split the API and make error handling and cancellation harder to reason about.
- If a hot path shows GC pressure, optimize that path with `ValueTask` or `IValueTaskSource`, not with a new promise type.

## Tests

The core has NUnit edit-mode tests. To run them from a project, add the package to `testables` in `Packages/manifest.json`:

```json
"testables": ["com.varadig.gotocore"]
```

then open **Window → General → Test Runner → EditMode**.

## Project layout

```
Runtime/Core        GotoCore.Runtime     pure C#, no UnityEngine (messaging, requests, commands, model, MVC, context, logging, storage)
Runtime/Unity       GotoCore.Unity       ViewBase, UnityLogSink, UnityStorage
Runtime/VContainer  GotoCore.VContainer  RegisterGotoCore / RegisterCommand / RegisterController, GotoCoreLifetimeScope
Samples~/Counter                         MVC + VContainer example
Samples~/ClientServer                    ASP.NET server + Unity client for requests (sample)
Server~/                                 GotoCore.Core.csproj (netstandard2.1) and NUnit tests for .NET 8 (ignored by Unity)
Tests/Editor        GotoCore.Tests.Editor
```
