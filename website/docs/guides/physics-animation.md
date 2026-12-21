---
title: NetworkRigidbody and NetworkAnimator
description: Configure physics authority and replicate Animator parameters and triggers.
---

## Network a dynamic Rigidbody

Add `Rigidbody`, `NetworkObject`, [NetworkTransform](../components/network-transform.md) and `NetworkRigidbody` to the root. Set **Position** and **Rotation** to **Server** for server simulation.

| NetworkRigidbody setting | Default | Effect |
| --- | --- | --- |
| Auto Update Kinematic State | On | Keep remote replicas kinematic as authority changes. |
| Auto Set Kinematic On Despawn | On | Keep released and pooled bodies kinematic. |
| Max Remote Push Speed | 3 units/s | Limit the requested speed of a cross-worker push. |
| Max Remote Push Force | 30 | Cap the contribution of one cross-worker push. |

## Apply physics only on authority

```csharp title="AuthoritativeForce.cs"
using AtlasNet;
using UnityEngine;

public sealed class AuthoritativeForce : NetworkBehaviour
{
    [SerializeField] private Rigidbody body;
    [SerializeField] private Vector3 acceleration = new(0f, 0f, 2f);

    private void FixedUpdate()
    {
        if (!HasAuthority || body.isKinematic) return;

        body.AddForce(acceleration, ForceMode.Acceleration);
    }
}
```

Only the resulting pose replicates. A collision callback or an applied force does not automatically run on every replica.

## Experimental contact delegation

Enable **Delegate Physics Contacts** on both workers. Set **Shard Ghost Halo Radius** large enough to keep both objects visible across the boundary. Use unparented, server-simulated props with automatic kinematic updates.

The driver's worker temporarily simulates a prop's ghost. The original worker stays authoritative and publishes the received pose and velocity. Separation, reassignment or lease expiry ends delegation.

- **Opposing pushes:** One driver holds the lease. Other workers' forces are not combined.
- **Stacks:** Bodies transfer independently and may slide or tip. Joints and atomic group migration are unsupported.
- **Custom forces:** Code guarded by `HasAuthority` stays on the original shard. Test custom motors separately.

## Network an Animator

Add `NetworkAnimator` to the network root. Assign the child Animator. Use matching controllers on all peers.

| Setting | Default | Effect |
| --- | --- | --- |
| Animator | Automatic | Finds a child Animator when unassigned. Assign explicitly if several exist. |
| Authority Mode | Server | Choose Owner for owner-driven presentation. |
| Send Interval (Ticks) | 1 | How often to check for changes. |
| Synchronize Layer Weights | Off | Include layer weights in updates. |
| Parameters to Synchronize | No manual exclusions | Uncheck local-only parameters. Curve-controlled parameters are excluded. |

### Trigger an animation

Call on the selected writer. Use the network component for transient triggers.

```csharp
networkAnimator.SetTrigger("Reload");
```

To cancel a pending trigger, call `networkAnimator.ResetTrigger("Reload")`. Both methods accept a string or an Animator parameter hash. Resetting a trigger does not rewind an animation already playing.

## What animation replication does not cover

Camera shake, IK, procedural recoil and particles run locally. Use an [observer RPC](./rpcs.md) for a one-time effect or a [network variable](./network-variables.md) for a state new observers should see.
