---
title: Run your first session
description: Run the Client Authority sample in Editor Loopback, then choose a networked test.
---

## Start a local host

1. [Install AtlasNet Unity](./installation.md) and import **00 Shared** followed by **01 Client Authority**.
2. Open `01_ClientAuthority` from the imported sample. Select its `NetworkManager` and confirm **Editor Loopback** is enabled.
3. Enter Play Mode and click **Start Local Host** in the sample panel.
4. Move with WASD, look with the mouse, and press Space to jump. Press **F** to exercise the sample RPC and replicated counter. Check the Unity Console if the expected feedback does not appear.
5. Exit Play Mode to stop the session.

Editor Loopback runs one host inside the Editor process. It is useful for checking prefab registration, owner input, and gameplay callbacks. Test network latency, remote observers, late join, and worker handoffs on an AtlasNet deployment.

## Where to go next

| Goal | Start here |
| --- | --- |
| Network a prefab in your own scene | [Prefabs and components](../guides/prefabs-components.md) |
| Compare input, movement, physics, or prediction | [Sample scenes](./samples.md) |
| Join the same world from two devices | [Deploy Native Soccer](../deployment/native-soccer.md) |
| Learn what moves between shards | [Interest, ghosts, and handoff](../guides/interest-handoffs.md) |
