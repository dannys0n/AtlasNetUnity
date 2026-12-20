---
title: Interest, ghosts, and handoff
description: Understand which replicas are visible and what happens when an entity changes simulation shard.
---

## Interest controls which replicas you receive

A client can have a Unity replica only for a subset of the world. AtlasNet routes visibility using the deployed backend's spatial and observer rules. A missing result from `NetworkManager.TryGet` means the entity is absent from this instance's replica set. It can still exist elsewhere.

A **ghost** is a replica of an entity simulated on another worker. Use `HasAuthority` to decide whether to run simulation and `IsOwner` to decide who reads player input. See [ownership and authority](../concepts/authority.md).

## What happens at a handoff?

A handoff changes the shard responsible for simulation. The entity keeps its `EntityId` and changing shards alone leaves its controlling session in place. Code keyed by a shard ID will need to handle reassignment. Use entity and session IDs for gameplay references.

On the destination, initialize from the incoming state. Check `HasAuthority` before each simulation step and use `OnSimulationAuthorityChanged()` for local behavior that needs to respond when authority changes. Keep cameras, UI, and other client presentation independent of the server assignment.

## Replicated and private state

Use [network variables](./network-variables.md) and built-in network components for state that observers need, including late joiners. For additional private simulation state, pair `WriteHandoffState(NetWriter)` with `ReadHandoffState(NetReader)`. For example, serialize elapsed time for a server-side lifetime timer and read it back in the same order and type. Avoid resetting restored fields in a lifecycle callback. Keep scene objects, coroutines, and worker-local services outside the payload.

Use [RPCs](./rpcs.md) for transient effects. A past wave or impact should come from its original event, while a durable value such as the score should remain in replicated state.

## Debug views

Use the **Remote Manager** in [Native Soccer](../deployment/native-soccer.md) to inspect reported shard regions. Compare that view with the entity's `SimulationShardId`, `AuthorityEpoch`, and local `HasAuthority` when diagnosing a handoff. Debug geometry shows the backend's reported partition and visibility depends on which replicas a viewer receives.

Test with at least two running shards and a separately joined client. Move across a visible boundary and check that the entity survives, the authoring shard changes, and state such as team color stays consistent. Then join a new client and check its initial state.

The package's [backend contract](https://github.com/dannys0n/AtlasNetUnity/blob/main/Packages/com.atlasnet.unity/Documentation~/AuthorityBackendContract.md) describes adapter interfaces and design expectations. See [backend compatibility](../reference/backends.md) for the current gameplay surface.
