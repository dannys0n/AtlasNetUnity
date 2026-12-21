---
title: Spawn and despawn
description: Create an entity, assign its owner and release a local replica.
---

## Prefab registration comes first

[Register the prefab](./prefabs-components.md#register-spawnable-prefabs) on every peer. The manager spawns the **Default Player Prefab** for connecting players. Use `Spawn` for additional objects.

## Spawn a registered prefab

Call on an Editor Loopback host or active AtlasNet shard.

```csharp
NetworkObject spawned = manager.Spawn(
    pickupPrefab, new Vector3(0f, 1f, 0f), Quaternion.identity);
```

| Argument | Type | Meaning |
| --- | --- | --- |
| `prefab` | `NetworkObject` | Registered prefab asset |
| `position` | `Vector3` | Initial world position |
| `rotation` | `Quaternion` | Initial world rotation |
| `owner` | `SessionId` | Optional controlling session. Omit for an unowned object. |

**Returns** the spawned `NetworkObject`. Native registration can time out. Native clients should request a spawn through a validated [authority RPC](./rpcs.md) because the adapter does not implement `RequestSpawn`.

## Coordinate components on one object

Each phase runs in Inspector order on the root's network behaviours.

| Callback | Use |
| --- | --- |
| `public override void OnNetworkSpawn()` | Read initial state and subscribe to changes. |
| `protected override void OnNetworkPostSpawn()` | Access initialized sibling components. |
| `public override void OnNetworkPreDespawn()` | Read sibling state before cleanup. |
| `public override void OnNetworkDespawn()` | Unsubscribe and release local resources. |

## Despawn the entity

```csharp
if (HasAuthority)
    NetworkObject.Despawn();
```

Server code can also call `manager.Despawn(obj)`. Unity's `Destroy` alone removes only a local instance.

## Interest eviction is not deletion

`OnNetworkDespawn` also runs when a local replica leaves interest. Award kills or delete persistent data only after an authoritative gameplay event. Both `TryGet` and `SpawnedObjects` describe the local replica set.
