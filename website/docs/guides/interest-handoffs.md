---
title: Interest, ghosts and handoffs
description: Configure visibility, transfer private state and verify a shard crossing.
---

**Interest** determines which replicas a client receives. **Authority** determines which shard simulates an entity. Losing sight of an object and transferring its simulation are independent operations.

## Interest controls which replicas you receive

Add [NetworkInterestSource](../components/network-interest-source.md) to the registered native player prefab root before starting the shards.

| Field | Default | Effect |
| --- | --- | --- |
| Radius | 8 world units | Entry distance for spatial interest |
| Exit Padding | 1 world unit | Extra distance before dropping a visible replica |

With these defaults, a replica enters at 8 units and can stay visible out to 9. This reduces repeated spawning at the edge. Other backend visibility rules still apply.

**Shard Ghost Halo Radius** on [NetworkManager](../components/network-manager.md#shard-settings) controls neighboring server replicas separately. A server ghost has `IsServer` but lacks `HasAuthority`.

## What happens at a handoff?

1. AtlasNet assigns simulation to a different shard.
2. The entity retains its `EntityId` and controlling session. The assignment changes its `SimulationShardId` and `AuthorityEpoch`.
3. In `OnSimulationAuthorityChanged()`, check `HasAuthority` before running simulation.

## Replicated and private state

| Data | Mechanism |
| --- | --- |
| Health visible to new observers | [NetworkVariable](./network-variables.md) |
| A one-time impact | [Observer RPC](./rpcs.md) |
| Remaining lifetime known only to the simulation | Handoff state |

Store private state in matching write and read overrides on a `NetworkBehaviour`.

```csharp
private float remainingSeconds = 10f;

protected override void WriteHandoffState(NetWriter writer)
{
    writer.Write(remainingSeconds);
}

protected override void ReadHandoffState(NetReader reader)
{
    remainingSeconds = reader.ReadFloat();
}
```

Read each field in the same order and type. Avoid resetting restored values in spawn callbacks. Keep worker-local services, coroutines and scene references out of the payload.

## Debug views

Use [Native Soccer](../deployment/native-soccer.md) with at least two active shards. Open **Remote Manager**, move a second client across a boundary and compare its entity and shard IDs. Expect the entity ID and team to stay constant. Join another client in range to check the initial state.

A failed `TryGet` only means the entity has no local replica. See [despawn and interest eviction](./spawning.md#interest-eviction-is-not-deletion).
