---
title: Run your first session
description: Run Starter Kit in Editor Loopback, then choose a networked test.
---

## Start a local host

1. [Install AtlasNet Unity](./installation.md) and import **Starter Kit**.
2. Open `Scenes/StarterKit`. On NetworkManager enable **Editor Loopback** and **Start Automatically**.
3. Press Play and move with WASD.

## Check the result

One owned player should appear in the Hierarchy. Its position should change with input.

| Symptom | Check |
| --- | --- |
| No player | [Default Player Prefab and Network Prefabs Lists](../guides/prefabs-components.md#register-spawnable-prefabs) |
| Player stays still | [Input settings](./installation.md#input-settings) |
| Second client cannot join | Loopback runs one in-process session. Use a [local cluster](../deployment/native-soccer.md#local-cluster) for multiple clients. |

## Where to go next

| Goal | Start here |
| --- | --- |
| Network a prefab in your own scene | [Prefabs and components](../guides/prefabs-components.md) |
| Compare input, movement, physics, or prediction | [Sample scenes](./samples.md) |
| Join the same world from two devices | [Deploy Native Soccer](../deployment/native-soccer.md) |
| Learn what moves between shards | [Interest, ghosts, and handoff](../guides/interest-handoffs.md) |
