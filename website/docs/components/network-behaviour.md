---
title: NetworkBehaviour
description: "Base class for gameplay scripts that receive network callbacks, declare replicated fields or send RPCs."
---

Base class for gameplay scripts that receive network callbacks, declare replicated fields or send RPCs.

**Placement** — Derive a script from this class and attach it beside the root [NetworkObject](./network-object.md). There are no shared Inspector settings.

## Example

Assign a child camera to **Player Camera**. Disable it on the prefab so it stays off until ownership is known.

```csharp
using AtlasNet;
using UnityEngine;

public sealed class PlayerView : NetworkBehaviour
{
    [SerializeField] private Camera playerCamera;

    public override void OnNetworkSpawn() => playerCamera.enabled = IsOwner;
    public override void OnGainedOwnership() => playerCamera.enabled = true;
    public override void OnLostOwnership() => playerCamera.enabled = false;
    public override void OnNetworkDespawn() => playerCamera.enabled = false;
}
```

## Callbacks

| Override | Use |
| --- | --- |
| `OnNetworkSpawn()` | Read current values and subscribe to changes. |
| `OnNetworkPostSpawn()` | Access initialized sibling behaviours. This override is protected. |
| `OnNetworkTick()` | Run tick-based logic. Check `HasAuthority` for simulation. |
| `OnSimulationAuthorityChanged()` | Recheck which replica can simulate. |
| `OnOwnershipChanged(previousOwner, currentOwner)` | Refresh session-specific references. |
| `OnNetworkObjectParentChanged(parent)` | React to a network parent change. |
| `OnNetworkPreDespawn()`, `OnNetworkDespawn()` | Inspect sibling state, then release local resources. |

## State and messages

Use [NetworkVariable](../guides/network-variables.md) for current values and [RPCs](../guides/rpcs.md) for requests or events. For shard-private state, implement [WriteHandoffState and ReadHandoffState](../guides/interest-handoffs.md#replicated-and-private-state).

[View NetworkBehaviour source](https://github.com/dannys0n/AtlasNetUnity/blob/main/Packages/com.atlasnet.unity/Runtime/NetworkBehaviour.cs)
