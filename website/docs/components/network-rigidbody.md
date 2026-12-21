---
title: NetworkRigidbody
description: "Runs 3D physics on the transform writer and keeps remote bodies kinematic by default."
---

Runs 3D physics on the transform writer and keeps remote bodies kinematic by default.

**Placement** — Add Rigidbody, NetworkObject and [NetworkTransform](./network-transform.md) on the same GameObject. Set the transform target to this root and enable both position and rotation.

## Authority

| Position and rotation | Dynamic simulation |
| --- | --- |
| Server / Server | Replica with `HasAuthority` |
| Owner / Owner | Client with `IsOwner` |

Mixed writers or a child target cause a spawn error. The simulating body restores its original kinematic setting. Start with **Is Kinematic** off for a dynamic body.

## Inspector

| NetworkRigidbody setting | Default | Effect |
| --- | --- | --- |
| Auto Update Kinematic State | On | Keep remote replicas kinematic as authority changes. |
| Auto Set Kinematic On Despawn | On | Keep released and pooled bodies kinematic. |
| Max Remote Push Speed | 3 units/s | Limit the requested speed of a cross-worker push. |
| Max Remote Push Force | 30 | Cap the contribution of one cross-worker push. |

## Apply forces

On a server-written body, apply forces in `FixedUpdate` only when `HasAuthority` is true and the body is dynamic. For owner-written bodies check `IsOwner` instead.

See [the force example](../guides/physics-animation.md#apply-physics-only-on-authority) and [experimental contact delegation](../guides/physics-animation.md#experimental-contact-delegation) for cross-shard limits.

[View NetworkRigidbody source](https://github.com/dannys0n/AtlasNetUnity/blob/main/Packages/com.atlasnet.unity/Runtime/NetworkRigidbody.cs)
