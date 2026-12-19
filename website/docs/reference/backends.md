---
title: Backend compatibility
description: Select single-process Editor Loopback or the native AtlasNet adapter.
---

| Task | Editor Loopback | AtlasNet adapter |
| --- | --- | --- |
| Start | `StartHost()` inside Unity Editor | AtlasNet launches the Linux Unity shard with IPC arguments. A separate client calls `StartClient()` |
| Connect peers | One in-process session | Windows UDP and browser WebSocket through configured ingress |
| Spawn from authoritative server code | `Spawn(...)` on the running host | `Spawn(...)` on an active shard with a registered prefab |
| Replicate object state | Exercise gameplay and callbacks locally | Replicate transforms, Animator state, variables, and supported entity RPCs |
| Verify interest and handoffs | Single worker | Use a deployment with multiple shards |

With **Editor Loopback** off and **Backend Override** empty, the manager selects the AtlasNet adapter. Set the client address and port before calling `StartClient()`. Use the join link for the Web sample and the native ingress address for the Windows sample. Deployments decide which listeners are reachable.

The native adapter currently leaves `RequestSpawn`, named messages, and `NetworkManager.DisconnectClient` unavailable. The last item refers to the public gameplay API. Closing a connection still goes through AtlasNet's connection lifecycle.

Use `NetworkHide(session)` and `NetworkShow(session)` on an authoritative object to control replica visibility. Validate gameplay permissions independently.

See [API quick reference](./api.md) for common members or [Deploy Native Soccer](../deployment/native-soccer.md) for the complete workflow.
