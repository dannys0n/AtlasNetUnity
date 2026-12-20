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

## Which shard should handle the call?

Use `HasAuthority` on the entity before changing gameplay state. `RequestSpawn` requires an authoritative source. The native adapter currently performs a synchronous spawn on that shard. Named messages support up to 3,900 payload bytes on native and 60 KiB in Editor Loopback. Check `SupportsNamedMessages` for other providers.

Call `DisconnectClient(session, reason)` on the shard simulating the connected player or observer. It revokes subsequent client commands on that actor and asks the client to disconnect. Revocation follows the actor through handoff. Ingress owns socket closure. A client that ignores the notice can stay connected and receive traffic. Loopback ends its single session immediately.

Custom providers can implement `IShardDiagnostics` for region visualization. Omitting it leaves the debug overlay empty and has no effect on authority.

Use `NetworkHide(session)` and `NetworkShow(session)` on an authoritative object to control replica visibility. Validate gameplay permissions independently.

See [API quick reference](./api.md) for common members or [Deploy Native Soccer](../deployment/native-soccer.md) for the complete workflow.
