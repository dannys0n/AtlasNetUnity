---
title: Run your first session
description: Run Starter Kit in Editor Loopback, then choose a networked test.
---

## Start a local host

1. [Install AtlasNet Unity](./installation.md) and import **Starter Kit**.
2. Open `StarterKit` from the imported sample. Select its `NetworkManager` and confirm **Editor Loopback** is enabled.
3. Press Play. The manager starts a local session automatically.
4. Move with WASD. Inspect the spawned player and its owner-written NetworkTransform.
5. Exit Play Mode to stop the session.

Editor Loopback runs one host inside the Editor process. It is useful for checking prefab registration, owner input, and gameplay callbacks. Test network latency, remote observers, late join, and worker handoffs on an AtlasNet deployment.

## Check the result

In Play Mode, select the spawned player in the Hierarchy. Its NetworkObject should have a local owner. Move with WASD and confirm that the player's position changes. If the player is missing, check **Player Prefab** and **Network Prefabs Lists** on the manager. If it appears but stays still, check [input settings](./installation.md#input-settings).

## Where to go next

| Goal | Start here |
| --- | --- |
| Network a prefab in your own scene | [Prefabs and components](../guides/prefabs-components.md) |
| Compare input, movement, physics, or prediction | [Sample scenes](./samples.md) |
| Join the same world from two devices | [Deploy Native Soccer](../deployment/native-soccer.md) |
| Learn what moves between shards | [Interest, ghosts, and handoff](../guides/interest-handoffs.md) |
