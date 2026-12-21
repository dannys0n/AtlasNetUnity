---
title: WorldBackendProvider
description: "ScriptableObject factory for a custom world backend."
---

ScriptableObject factory for a custom world backend.

## Setup

1. Derive a ScriptableObject from `WorldBackendProvider` and implement `CreateBackend`.
2. Assign the asset to [NetworkManager](./network-manager.md) → **Backend Override**. Leave the field empty for the built-in adapter.
3. Disable **Editor Loopback** when testing the provider.

## CreateBackend

```csharp
public abstract IWorldBackend CreateBackend(NetworkManager runtime);
```

The manager passes itself as `runtime`. Return a non-null backend for this manager. A custom provider owns its worker startup path.

## Configure in code

```csharp
// Before starting the manager
manager.SetBackend(provider);
```

Changing providers while networking is running throws `InvalidOperationException`. Import [Developer Reference](../getting-started/samples.md#developer-reference) and see `Advanced/ReferenceBackendProvider.cs` for a backend that logs replica removal.

[View WorldBackendProvider source](https://github.com/dannys0n/AtlasNetUnity/blob/main/Packages/com.atlasnet.unity/Runtime/WorldBackendProvider.cs)
