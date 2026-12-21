---
title: Network a prefab
description: Create and register a player prefab in a Unity scene.
---

Start with a scene containing one [NetworkManager](../components/network-manager.md) and a player prefab.

## Set up the prefab

1. Add [NetworkObject](../components/network-object.md) to the player root.
2. Add your [NetworkBehaviour](../components/network-behaviour.md) scripts to the same root. AtlasNet discovers behaviours on that GameObject only.
3. Add [NetworkTransform](../components/network-transform.md) for movement. For the [owner movement example](./movement.md#client-authoritative-movement), set **Position** and **Rotation** to **Owner**.
4. Save the prefab. Keep meshes, cameras and animation rigs on children.

```text
Player
├── NetworkObject
├── CharacterController
├── NetworkTransform
├── OwnerMovement
└── Model
    └── Animator
```

Use `using AtlasNet;` in gameplay scripts. If you use an assembly definition, reference `AtlasNet.Unity`.

## Register spawnable prefabs

A [NetworkPrefabsList](../components/network-prefabs-list.md) can be shared by multiple managers.

1. In the Project window, select **Create → AtlasNet → Network Prefabs List**.
2. Add each spawnable prefab to **Network Prefabs**.
3. Assign the list to **NetworkManager → Network Prefabs Lists**.
4. Assign the registered player to **Default Player Prefab** for automatic player spawning.

Keep registrations, behaviour order, replicated fields and RPC signatures consistent across builds. Unity generates the prefab ID from the prefab asset. Preserve its `.meta` file.

## Verify the player

Enable **Editor Loopback** and **Start Automatically** on the manager. Press Play. Check that one player appears and responds to input. If a second player appears, check whether your startup code also calls `Spawn`.

Placing a prefab in the scene or calling `Instantiate` creates a local object. Use [Spawn](./spawning.md) for runtime network entities.

## NetworkManager Inspector

See [manager settings](../components/network-manager.md) and [client endpoints](../components/transport.md).

## Choose transform writers

| Movement | Position | Rotation |
| --- | --- | --- |
| Owner movement and aim | Owner | Owner |
| Server movement and owner aim | Server | Owner |
| Server physics | Server | Server |

## Other components

- [NetworkRigidbody and NetworkAnimator](./physics-animation.md) for physics and animation
- [NetworkInterestSource](./interest-handoffs.md) for player visibility
- [Developer Reference](../getting-started/samples.md#developer-reference) for prefab examples
