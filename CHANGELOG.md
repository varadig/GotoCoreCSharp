# Changelog

## [Unreleased]

Unreleased APIs (requests, commands, serialization) may still change.

### Added
- Requests: `Route<TRequest, TResponse>` as `LocalRoute` (in-process only) or `RemoteRoute` (wire, optionally idempotent), shared by client and server.
- `RequestRouter` with `Respond`, `Request`, `Freeze` and `HandleAsync` for the server side. Handlers can take a `RequestContext` with the caller set by the server host, the request id and the per-request service scope.
- `RemoteRequester` with `IRemoteTransport`, `IMessageSerializer`, optional timeout.
- Wire errors: `RequestRejectedException` (code and message from the handler) and `RequestNoReplyException` (no reply, retry-safe with the same request id). Unexpected exceptions become `internal` and are logged.
- Protocol version in every envelope, with a clear refusal on mismatch.
- `IIdempotencyStore` and `InMemoryIdempotencyStore`: idempotent routes run at most once per request id; rejections are replayed.
- `SerializerConformance.VerifyRoundTrip` to check message types with any serializer.
- `IAsyncCommand<TMessage>` with `CommandMap.MapAsync` and `RegisterAsyncCommand`: cancelled on dispose; errors logged through `ILog`.
- `Server/GotoCore.Core.csproj` (netstandard2.1) and NUnit tests (`Server/Tests`), including System.Text.Json conformance tests.
- `Samples~/ClientServer`: ASP.NET server with an authenticated, idempotent `grant-item` request, and a Unity client transport.

### Changed
- Unity minimum version is 6000.3.
- Wire messages are `[Serializable]` with public non-readonly fields (see README). `readonly struct` messages with get-only properties lose their data in `System.Text.Json`.
- `CommandMap` takes an `ILog` for async errors instead of an error callback.

### Fixed
- `FileStorage` replaces existing files with `File.Replace` and uses unique temp names. The old code deleted the target before moving the new file, so a failure lost it.
- `ObservableProperty` notifies later listeners with the latest value when a listener sets the property during notification.

### Removed
- `RequestRoute.Of`: route names came from `Type.FullName`, which differs between Mono, IL2CPP and .NET 8 for generic types.

## [2.0.0] - 2026-11-24

Rewritten as a Unity package (`com.varadig.gotocore`).

### Added
- Typed `MessageBus` (`IPublisher` / `ISubscriber`) replacing string-named notifications.
- `ICommand<TMessage>` and `CommandMap` replacing named services with parameter dictionaries.
- `ObservableProperty<T>` for models, `ControllerBase`, and `ViewBase` for MonoBehaviour views.
- `IAppContext` with typed `ContextKey<T>`, replacing the `CoreContext` singleton.
- `ILog` with sinks (`UnityLogSink`, `FileLogSink`, `MemoryLogSink`, `ConsoleLogSink`).
- `IFileStorage` with atomic writes and root-confined paths.
- Optional VContainer integration: `RegisterGotoCore`, `RegisterCommand`, `RegisterController`, `GotoCoreLifetimeScope`.
- Counter sample and edit-mode tests.

### Removed
- Global singletons, the string-keyed service container, the XNA/MonoGame `CoreGame` class, UDP socket helpers and the bundled Newtonsoft.Json DLLs. The 1.x code is available under the `legacy-2017` tag.
