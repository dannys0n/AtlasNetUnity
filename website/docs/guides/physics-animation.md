---
title: Physics and animation
description: Configure server-authored Rigidbody simulation and reproduce Animator events without duplicating gameplay.
---

## Network a dynamic Rigidbody

On the same prefab root, add:

- `NetworkObject`
- A non-kinematic Unity `Rigidbody` and appropriate collider
- `NetworkTransform`, targeting that root, with position and rotation enabled
- `NetworkRigidbody`

Set **both transform writers to Server**. For server physics use **Configure NetworkTransform for Rigidbody** with the position writer set to Server. Both channels must target the root and share a writer.

`NetworkRigidbody` makes non-authoritative copies kinematic. By default the authoritative worker runs dynamic physics and replicas follow its transforms. It also transfers linear and angular velocity during local handoff. The authoritative body retains its prefab's Rigidbody interpolation setting; remote motion is handled by transform replication.

**Auto Update Kinematic State** follows authority changes. **Auto Set Kinematic On Despawn** parks a pooled body. If you disable automatic updates, restore the desired mode yourself on reuse.

## Apply physics only on authority

This complete component assumes the above root setup:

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

Do not set velocity or apply forces on kinematic ghosts. A network tick can collect/send input while `FixedUpdate` applies the cached input to Unity physics, as the physics player sample does. That is separate from the CharacterController example's network-tick motor.

For a physics player, freeze root rotation axes as appropriate for your motor and put client-written mouse aim on a separate camera/weapon pivot. Avoid competing mouse yaw and Rigidbody root rotation writers.

:::warning This is not distributed PhysX
Forces and collision callbacks are not automatically replicated. Workers do not share one deterministic physics simulation. Cross-worker collision gameplay, ghost collider policy, handoff at contact, and lag compensation need explicit design/testing; adding `NetworkRigidbody` does not solve them.
:::

## Experimental contact delegation

Enable **Delegate Physics Contacts** in NetworkManager on both native workers. Set **Shard Ghost Halo Radius** to cover the bodies and their travel through the region transfer margin. Both workers need an up-to-date ghost of the other body. Leave this feature off for normal deployments.

Use unparented, dynamic 3D bodies with automatic kinematic updates and server transform writers. A player pushes a server-owned body, or the lower entity ID drives a pair of server-owned bodies. The driver temporarily simulates the other body's ghost. Its owner stays kinematic, receives the pose and velocities and continues publishing authoritative state. Separation, authority changes or expired leases restore normal simulation.

This prototype targets passive props. A script that applies forces only on the owning shard cannot drive a lent body. Collision effects and custom gameplay state do not automatically follow the simulation. Test contact on two workers before using it in gameplay. One driver can borrow up to three server-owned props, including a box resting on another borrowed box on the same lending worker. Each owner grants one lease per prop. A competing player remains on their own worker. Its ghost can block the prop on the simulating worker, so opposing pushes can favor one side under latency. The solver does not combine player forces across workers.

Stack members can transfer at different times. Test for sliding and tipping, especially when the top body is waiting for a grant. The prototype does not provide atomic migration, joint transfer or arbitrary contact graphs.

## Network an Animator

Put `NetworkAnimator` on the network root and assign the intended Animator, even if it lives in a child. Add one networking component per independently synchronized Animator.

Choose **Authority Mode = Owner** for deliberately owner-authored presentation, or **Server** when authoritative gameplay drives animation. Bool/int/float parameters and changed layer states are synchronized by the component.

Uncheck parameters that should stay local. Parameters driven by an active animation curve are automatically excluded from updates and snapshots. State changes still replicate even when a local parameter causes them. Enable **Synchronize Layer Weights** on matching builds for additional layers. Developer Reference 03 shows both settings.

Before networking, a trigger might be:

```csharp
animator.SetTrigger("Reload");
```

For a networked transient trigger, use:

```csharp
networkAnimator.SetTrigger("Reload");
```

`networkAnimator` is your assigned `NetworkAnimator` reference. Only its configured writer should call it. Ordinary `Animator.SetTrigger` can be consumed before a networking sample catches it and is not enough to guarantee a replicated event.

Call NetworkAnimator.ResetTrigger("Reload") on the writer to cancel a pending trigger. Both SetTrigger and ResetTrigger also accept an Animator.StringToHash result. Resetting does not rewind an active transition.

## What animation replication does not cover

`NetworkAnimator` does not automatically synchronize procedural recoil, camera sway, aim IK, weapon selection hierarchies, bullet impacts, or shell particles. Replicate persistent selection/aim as state and transient cosmetics as events, then render them locally.

For ghost muzzle flashes, impacts, or shell ejection, use **that ghost's** current weapon/muzzle/ejection transform. Do not reuse the owning client's world transform on another machine. First-person overlay shaders should not be used for other players' world visuals.

Keep simulation and cosmetic effects separate. An observer RPC may play visuals on interested replicas, but those copies must not also apply damage or spawn a second authoritative projectile. Avoid Animator root motion writing the same transform that your motor and `NetworkTransform` already control.
