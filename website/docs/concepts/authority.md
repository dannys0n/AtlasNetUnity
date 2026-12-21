---
title: Ownership and authority
description: Choose the right guard for input, simulation and server tasks.
---

A client can own a player while a server shard simulates its movement. Check the role required by each operation.

## Three questions, three checks

| Check | True when | Use for |
| --- | --- | --- |
| `IsOwner` | The local session owns this object | Input, camera, HUD |
| `HasAuthority` | This replica currently simulates the entity | Damage, AI, server physics |
| `IsServer` | This process runs a server role | Server services and diagnostics |

A server can hold a read-only **ghost** of another shard's entity. On that copy `IsServer` is true and `HasAuthority` is false. Guard damage with `HasAuthority` to avoid applying it twice.

## Ownership does not grant every write

Set the writer for each [transform channel](../components/network-transform.md) and [network variable](../guides/network-variables.md). For example, a client can write its aim rotation while the shard writes position and health.

## Identity survives handoff

| Identifier | Identifies | Changes when |
| --- | --- | --- |
| `PrefabId` | Registered prefab asset | A different prefab asset is used |
| `EntityId` | Live network object | The object despawns and a new one spawns |
| `OwnerSession` | Controlling session | Ownership changes |
| `SimulationShardId` | Simulating shard | Simulation transfers |
| `AuthorityEpoch` | Assignment version | A handoff commits |

## Handoff is not ownership transfer

Crossing a boundary can change the simulation shard while the same player keeps control. Send requests to `SendTo.Authority` rather than caching the shard address.

| Callback | Response |
| --- | --- |
| `OnSimulationAuthorityChanged()` | Recheck `HasAuthority` before continuing simulation. The callback can run during a transition. |
| `OnGainedOwnership()` / `OnLostOwnership()` | Enable or disable local controls. |
| `OnOwnershipChanged(previousOwner, currentOwner)` | Refresh owner-specific references. |

## A ghost is a local replica

The local object can disappear when it leaves interest. See [interest and handoffs](../guides/interest-handoffs.md) for lifetime and state transfer.
