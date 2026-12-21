---
title: Prefabs and components
description: Build a registered player prefab and configure AtlasNet's Unity components.
---

## Start with a normal Unity prefab

Drag `Packages/com.atlasnet.unity/Runtime/AtlasNetManager.prefab` into an empty scene. If a sample already has a manager, configure that instance.

Clone your working single-player prefab before networking it. Keep the source as a comparison, and leave meshes, animation controllers, cameras, and weapon pivots in their original hierarchy unless networking genuinely requires a change.

A basic setup can look like this:

```text
Scene
├── AtlasNetManager (NetworkManager, AtlasNetTransport)
└── Plane, Main Camera and Directional Light

Player prefab root
├── NetworkObject
├── CharacterController
├── OwnerMovement
├── NetworkTransform
├── NetworkInterestSource (optional native player interest)
└── Character (Animator)
```

**Attach each `NetworkBehaviour` to the same GameObject as its `NetworkObject`.** The current runtime discovers behaviours on that object, not recursively through all children. Components such as `NetworkTransform` and `NetworkAnimator` can reference child targets from the root.

You do not need to add networking to every visual child. Keep local cameras, HUD, particles, and render-only helpers ordinary Unity components unless they need their own network lifecycle.

Put your own scripts in `Assets` and import the `AtlasNet` namespace. If they belong to a custom assembly definition, add a reference to the package's **AtlasNet.Unity** assembly. Keep the package's editor/code-generation assemblies out of gameplay assembly references.

## Register spawnable prefabs

1. Add `NetworkObject` to the prefab root and save the prefab asset.
2. Create **AtlasNet → Network Prefabs List** through Unity's asset creation menu.
3. Add the player and other spawnable `NetworkObject` prefabs to the list's **Network Prefabs** list.
4. Assign the list to **NetworkManager → Network Prefabs Lists**.
5. Assign the same player to **Player Prefab** if it should spawn for connecting sessions.

The default player must also be registered. Leaving it empty is valid if you want to manage player spawning yourself.

`Prefab ID` is generated from the saved prefab's Unity asset identity and displayed read-only. It is not a number to obtain from the backend. Preserve prefab `.meta` files when moving a project between machines; intentionally duplicated prefabs have different identities and need their own registrations.

Every instance must use matching prefab registrations, behaviour order, variable fields, and RPC signatures. Do not run one client with yesterday's prefab against today's server.

:::warning Scene placement is not network spawning
**Synchronize Transform** includes the initial native replica root position and rotation. Disable it for custom placement. A NetworkTransform still synchronizes its own enabled channels. Use matching client and shard builds.

Putting a `NetworkObject` in a scene or calling ordinary `Instantiate` does not automatically register/spawn a network entity. Use the manager's spawn APIs. Automatic NGO-style in-scene object discovery is not implemented.
:::

## NetworkManager Inspector

For automatic startup, manual login and WebSocket addresses, see [Connect a client](./connections.md).

| Section / field | Purpose |
| --- | --- |
| **Network Settings → Network Transport** | Read-only reference to AtlasNet Transport on this GameObject. |
| **Network Settings → Tick Rate** | Networking and `OnNetworkTick` cadence; default `30` |
| **Connection Approval** | When enabled, assign `NetworkManager.ConnectionApprovalCallback` before startup on every admission shard. See Developer Reference 08 for a maintenance gate and spawn placement. The optional UnityTicket listener validates single-use tickets before shard selection. |
| **Prefab Settings → Force Same Prefabs** | Reject sessions with mismatched registered prefab IDs. |
| **Default Player Prefab** | Required for native player admission. Loopback can run without one. |
| **Network Prefabs Lists** | Reusable `.asset` registrations for spawnable prefabs |
| **AtlasNet Settings → Shard Inbox Budget (ms)** | Soft time limit for draining the Linux shard inbox per frame. Tick rate is configured separately. |
| **Backend Override** | Optional custom provider. When empty with Loopback off, the manager selects the AtlasNet adapter. |
| **Editor Testing → Editor Loopback** | Use a single in-process host in Play Mode. Disable to connect to AtlasNet. |
| **Start Automatically** | Call `StartHost()` from the manager’s `Start()`. Disable to initialize gameplay or display a menu before starting manually. Player builds ignore both switches. |

### AtlasNet Transport

Set **Connection Data** to the native UDP destination. Browser clients share the address and port unless **Override WebSocket Endpoint** is enabled. For a different browser listener, enter its host, optional proxy path and port under **Web Clients**. Enable **Use Secure WebSockets** for a TLS endpoint. Choose port 443 for standard HTTPS hosting. This does not provision TLS or open a listener.

Call `SetWebSocketEndpoint(host, port, secure)` before connecting. The override takes precedence over runtime connection data. Call `ClearWebSocketEndpoint()` to share the destination again. Both timeouts use seconds. Zero disables only the Unity disconnect watchdog.

In Play Mode, the Inspector shows role, tick, tracked entity IDs, local replicas, workers, authority, ghosts, and pending handoffs. These distinguish global directory tracking from actual local Unity objects.

## Choose transform writers

Under **Authority** on `NetworkTransform`, choose **Server** or **Owner** independently for **Position**, **Rotation** and **Scale**. Each dropdown appears when its channel is enabled. **Target** defaults to its own transform; assign a child explicitly if needed.

| Setup | Position | Rotation |
| --- | --- | --- |
| Client-authoritative movement/root yaw | `Owner` | `Owner` |
| Server-authoritative movement, owner root yaw | `Server` | `Owner` |
| Dynamic Rigidbody root | `Server` | `Server` |

Enable **Position** and **Rotation** only for channels this component should synchronize. Under **Axis to Synchronize**, select X, Y and Z separately for each channel. **Scale** is optional and off by default. It synchronizes local scale, so parent scale must match across copies.

Under **Delivery**, set **Send Interval (Ticks)** and choose whether to use compact deltas, quaternion compression or half precision. Check precision at the largest coordinates in your world.

**Interpolate** buffers and smooths received transform channels on clients. Locally owner-written channels are not corrected by those received server updates. Enable **Interpolate Owner** to smooth server-written position for the owning client. This adds buffering without predicting movement.

For a physics player, keep owner-written look on a separate visual/aim pivot. Do not make the Rigidbody root owner-rotated while also configuring it for server-authored physics.

## Other components

| Component | When to add it |
| --- | --- |
| `NetworkDiagnostics` | Inspect round-trip time, throughput and replica count on the manager |
| `NetworkSimulator` | Exercise the native client receive path with simulated network conditions on the manager |
| `NetworkRigidbody` | Server-simulated dynamic 3D physics; requires root `Rigidbody` and server/server `NetworkTransform` |
| `NetworkAnimator` | Replicate one Animator's parameters/states; use its `SetTrigger` for trigger events |
| `NetworkInterestSource` | Configure native player entry radius and exit padding on the registered player prefab root |
| `LocalDebugView` | Optional sample visualization, not a registered network prefab |

Only enable the owning player's camera, audio listener, input, and HUD. Remote visuals must use ordinary world depth testing; networking will not fix a first-person overlay shader that draws other players through walls.

See [movement](./movement.md), [physics and animation](./physics-animation.md), and [interest/handoff](./interest-handoffs.md) for practical usage.
