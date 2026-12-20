---
title: Spawn and despawn
description: Create canonical entities from registered prefabs and distinguish despawn from interest eviction.
---

## Prefab registration comes first

Add every spawnable prefab to a `NetworkPrefabsList` assigned to the manager. Calling `Instantiate` alone produces an ordinary local Unity instance, not a registered network entity.

The manager's **Default Player Prefab** automatically spawns for connecting sessions. Set it before starting the world. Do not also spawn another player in a session callback unless that is intentionally your own player-spawning strategy.

## Spawn a registered prefab

Call this from a running Editor Loopback host or an active AtlasNet shard:

```csharp
NetworkObject spawned = manager.Spawn(
    pickupPrefab,
    new Vector3(0f, 1f, 0f),
    Quaternion.identity);
```

This fragment assumes `manager` and a registered `NetworkObject pickupPrefab` reference. An optional `SessionId owner` assigns a controlling session; leaving it `default` creates an unowned entity.

On the native adapter, the call waits for AtlasNet entity registration and can time out. Use it for entity creation. The native adapter currently leaves `RequestSpawn` unavailable.

## Coordinate components on one object

AtlasNet calls each phase on the root's `NetworkBehaviour` components in Inspector order before moving to the next phase.

1. `public override void OnNetworkSpawn()` initializes each component.
2. `protected override void OnNetworkPostSpawn()` can use state initialized by sibling components. This does not wait for other entities.
3. `public override void OnNetworkPreDespawn()` can read sibling state before cleanup.
4. `public override void OnNetworkDespawn()` releases subscriptions and local resources.

Inside these callbacks, read `EntityId`, `OwnerSession`, `SimulationShardId` and `AuthorityEpoch` directly on the behaviour. Outside the spawned lifetime these properties return their default values. Check `IsSpawned` before using them because worker zero is valid. If both Unity and AtlasNet define `EntityId`, use `AtlasNet.EntityId` when declaring a variable explicitly.

## Despawn the entity

From its authoritative gameplay logic:

```csharp
if (HasAuthority)
    NetworkObject.Despawn();
```

Or call `NetworkManager.Despawn(obj)` on an eligible server. Do not use ordinary `Destroy` on one replica as a substitute for deleting a live network entity.

## Interest eviction is not deletion

When interest no longer includes an entity, the framework can remove a **local replica** while that entity continues to exist elsewhere. Its identity and authority do not change merely because a client/worker no longer sees it.

`OnNetworkDespawn` is a local network-lifecycle callback. Use it to release local subscriptions and resources; it does not mean “this entity permanently died in the world.” Code that awards a kill or deletes persistent data should use an explicit authoritative gameplay event.

`NetworkManager.TryGet(id, out obj)` and `SpawnedObjects` concern **resident local copies**. A failed lookup is not proof the entity has been canonically despawned.
