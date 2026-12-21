---
title: NetworkObject
description: "Gives a spawned prefab its network identity and tracks its owner and simulation shard."
---

Gives a spawned prefab its network identity and tracks its owner and simulation shard.

**Placement** — Add one to the root of the prefab. Put [NetworkBehaviour](./network-behaviour.md) scripts on that same GameObject. Save it and [register the asset](./network-prefabs-list.md).

## Inspector

| Property | Default | Effect |
| --- | --- | --- |
| Synchronize Transform | On | Send the initial root position and rotation to a native client creating this replica. |
| Prefab ID | Generated | Identifies the saved prefab asset. Read-only. |

Use [NetworkTransform](./network-transform.md) for continuous updates. Turning off **Synchronize Transform** leaves those channels independent.

## Runtime properties

| Property | Meaning |
| --- | --- |
| `IsSpawned`, `EntityId` | Whether this replica is active and which live entity it represents |
| `OwnerSession`, `IsOwner` | Controlling session and whether it belongs to this client |
| `IsPlayerObject`, `IsLocalPlayer` | Whether this is a player and whether it belongs to the local client |
| `IsOwnedByServer` | Spawned without a client owner |
| `SimulationShardId`, `AuthorityEpoch` | Current shard and assignment version |
| `HasAuthority`, `IsGhost` | Whether this replica may simulate and whether it is another shard's server replica |

## Methods

| Call | Purpose |
| --- | --- |
| `ChangeOwnership(session)`, `RemoveOwnership()` | Assign or clear the controlling session on authority. |
| `NetworkShow(session)`, `NetworkHide(session)` | Request per-session visibility on authority. |
| `TrySetParent(parent)`, `TryRemoveParent()` | Change the network parent. Check the Boolean result. World position is preserved by default. |
| `Despawn()` | Remove the entity from authoritative gameplay code. |

Use `SpawnAsPlayerObject(owner, manager)` for explicit player spawning. Omit the manager to use `NetworkManager.Singleton`. Avoid spawning a second player for an automatically admitted session.

See [spawn and despawn](../guides/spawning.md) for an example and [backend compatibility](../reference/backends.md) for adapter limits.

[View NetworkObject source](https://github.com/dannys0n/AtlasNetUnity/blob/main/Packages/com.atlasnet.unity/Runtime/NetworkObject.cs)
