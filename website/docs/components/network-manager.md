---
title: NetworkManager
description: Configure startup, player spawning, registration and shard settings.
---

Starts the local host, client or shard and tracks the network objects available to this process.

**Placement:** One active manager per scene setup. Drag `Packages/com.atlasnet.unity/Runtime/AtlasNetManager.prefab` into the scene. It includes [AtlasNetTransport](./transport.md).

Defaults below describe a newly added component. Prefabs and samples can override them.

## Network and prefab settings

| Inspector setting | Default | Effect |
| --- | --- | --- |
| Tick Rate | 30 Hz | Frequency of network ticks. Range 10–120. |
| Connection Approval | Off | Enable to evaluate admissions. Assign `ConnectionApprovalCallback` before startup on every admission shard. |
| Force Same Prefabs | On | Check the registered prefab IDs when joining. |
| Default Player Prefab | None | Assign the registered player to spawn for each player session. Required for native player admission. |
| Network Prefabs Lists | Empty | Assign the lists of prefabs this process can spawn. |
| Run In Background | On | Requests Unity updates while unfocused. Browsers can still throttle background tabs. |
| Log Level | Warnings | Controls AtlasNet logging. Unity errors and exceptions remain visible. |

## Client connection

| Setting | Default | Effect |
| --- | --- | --- |
| Auto Connect on Startup | Manual | Choose **Browser Only** for automatic Web entry or **All Clients** for automatic native entry as well. |
| Use Browser Host Address | Off | Derive the WebSocket endpoint from the page URL. |

[Connect a client](../guides/connections.md) covers manual login, automatic entry and endpoint selection.

## Editor testing

| Setting | Default | Effect |
| --- | --- | --- |
| Editor Loopback | Off | Run a single in-process host in Play Mode. |
| Start Automatically | Off | Call `StartHost()` during `Start` when loopback is enabled. |
| Approval Timeout (s) | 10 s | Limit the wait for pending local approval. |

**Connect Editor** overrides loopback for one Play Mode run. Player builds ignore the Editor testing settings.

## Shard settings

| Setting | Default | Effect |
| --- | --- | --- |
| Shard Inbox Budget (ms) | 4 | Soft per-frame limit for processing shard messages. One message may exceed it. |
| Shard Ghost Halo Radius | 0 | Distance in world units for neighboring shard replicas. Zero disables the halo. |
| Backend Override | None | Use the built-in backend unless a custom provider is assigned. |
| Delegate Physics Contacts | Off | Experimental contact simulation for up to three props. Requires a positive halo on both shards. |

For ticketed connections, use [TryGetUserId](../reference/api.md#authenticated-user-identity) on the shard simulating the player or spectator.

See [NetworkManager methods](../reference/api.md#networkmanager) and [backend compatibility](../reference/backends.md).

[View NetworkManager source](https://github.com/dannys0n/AtlasNetUnity/blob/main/Packages/com.atlasnet.unity/Runtime/NetworkManager.cs)
