---
title: NetworkTransportProvider
description: "ScriptableObject factory for a message transport used by a custom backend."
---

ScriptableObject factory for a message transport used by a custom backend.

The built-in native backend uses [AtlasNetTransport](./transport.md) for endpoint configuration. It does not load this provider. Use this extension only when your own backend manages the message transport.

## CreateTransport

```csharp
public abstract IMessageTransport CreateTransport(NetworkManager runtime, bool server);
```

| Argument | Meaning |
| --- | --- |
| `runtime` | Manager that owns the backend |
| `server` | True for the server role, false for a client |

## Lifecycle

1. Create the adapter during custom backend startup.
2. Subscribe to `Connected`, `Received` and `Disconnected` before polling.
3. Call `Poll()` during backend updates. Use `SendToServer` on clients or `SendTo` for a specific peer.
4. Dispose the adapter when the backend stops.

See [Developer Reference](../getting-started/samples.md#developer-reference) → `Advanced/ProviderExamples.cs` for a local echo test and `ReferenceTransportProvider.cs` for its implementation. The echo test runs entirely in process.

[View NetworkTransportProvider source](https://github.com/dannys0n/AtlasNetUnity/blob/main/Packages/com.atlasnet.unity/Runtime/WorldBackendProvider.cs)
