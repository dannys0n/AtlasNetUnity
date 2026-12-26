---
title: API quick reference
description: A compact source-linked reference for AtlasNet Unity's current public gameplay API.
---

Use this page to look up gameplay members. See [backend support](./backends.md) for runtime restrictions and [the C# source](https://github.com/dannys0n/AtlasNetUnity/tree/main/Packages/com.atlasnet.unity/Runtime) for full signatures.

## NetworkManager

See [Connect a client](../guides/connections.md) for Inspector settings, endpoint examples and a join button.

| Member | Meaning / constraint |
| --- | --- |
| `StartHost()` | Start an in-process Editor Loopback host |
| `StartServer()` | Start the server role. The native adapter expects shard IPC launch arguments. |
| `StartWorker()` | Backend-specific server entry point. AtlasNet launches shards separately. |
| `StartClient()` | Join the world as a client. For a login or role menu, keep startup on Manual and call this after setting connection data. |
| `AutoConnectOnStartup` | `ClientStartup.Manual` (default), `BrowserOnly`, or `AllClients`. Editor Loopback and dedicated worker startup take precedence. |
| `UseBrowserHostAddress` | Resolve the WebSocket endpoint from the hosting page on Web builds. Leave disabled for a separate gateway. |
| `NetworkManager.TryBrowserEndpoint(url, out host, out port, out manual)` | Resolve the HTTP or HTTPS deployment endpoint and detect the `join=manual` query parameter. |
| `ConnectionApprovalCallback` | Set `response.Approved` and optionally `Reason`, `Position` and `Rotation`. Use one handler. The legacy Boolean `ConnectionApproval` is an alternative. |
| `TryGetUserId(SessionId session, out string userId)` | Resolve a verified [ticket identity](#authenticated-user-identity) on the shard simulating that connection. |
| `OnConnectionRejected` | Server receives the rejected session ID and policy reason. |
| `DisconnectReason` | Read in `OnClientDisconnectCallback`. A failed native handshake can have session ID zero. |
| `EvaluateConnectionApproval(...)` | Synchronous backend providers call this before admitting a session. |
| `Stop()` | Stop this local session/role |
| `Spawn(prefab, position, rotation, owner = default)` | Spawn from a running host or active shard; returns `NetworkObject` |
| `RequestSpawn(source, prefab, position, rotation, owner = default)` | Spawn from a source simulated by this shard |
| `Despawn(obj)` | Canonical despawn or eligible authoritative-worker request |
| `TryGet(id, out obj)` | Look up a **local resident** entity replica |
| `SpawnedObjects`, `SpawnedCount` | Live local replicas, not every world entity |
| `TrackedEntityCount` | Backend-reported tracked count |
| `GetTransportCapabilities(peer)`, `TryGetPeerMetrics(peer, out sent, out ping)` | Connection capabilities and available outgoing-byte and round-trip metrics |
| `Tick`, `TickRate` | Current network tick and configured cadence |
| `SessionJoined`, `SessionLeft` | Session lifecycle events; not a durable account/reconnect system |
| `PlayerSpawnPosition` | Optional session-to-position callback for automatic player spawning |
| `IsRunning`, `IsServer`, `IsClient`, `IsHost`, `IsWorker` | Process/session role state |
| `LocalShardId`, `WorkerCount`, `LocalAuthorityCount`, `GhostCount`, `PendingHandoffCount` | Shard diagnostics. Native WorkerCount reports zero when the cluster count is unknown |

Editor Loopback supports pending approval and avatarless joins. Clear `Pending` last on the Unity main thread before the approval timeout. Native shards must decide synchronously and spawn the configured player or observer. The default Unity ingress accepts only the default player payload or reserved spectator marker. It returns a transport error to rejected clients. The detailed policy reason stays on the deciding shard. Treat connection data as untrusted.

See [manager source](https://github.com/dannys0n/AtlasNetUnity/blob/main/Packages/com.atlasnet.unity/Runtime/NetworkManager.cs) and its [local-worker partial](https://github.com/dannys0n/AtlasNetUnity/blob/main/Packages/com.atlasnet.unity/Runtime/NetworkManager.LocalWorkers.cs).

## NetworkObject and NetworkBehaviour

| Surface | Common members |
| --- | --- |
| `NetworkObject` | `EntityId`, `PrefabId`, `OwnerSession`, `SimulationShardId`, `AuthorityEpoch`, `SynchronizeTransform`, `IsPlayerObject`, `IsLocalPlayer`, `IsGhost`, `IsOwnedByServer`, `IsSpawned`, `IsOwner`, `HasAuthority`, `Manager`, `Despawn()` |
| `NetworkBehaviour` | `NetworkObject`, `NetworkManager`, `IsSpawned`, `IsPlayerObject`, `IsGhost`, `IsOwnedByServer`, `IsOwner`, `HasAuthority`, `IsServer`, `IsClient`, `IsHost`, `EntityId`, `OwnerSession`, `SimulationShardId`, `AuthorityEpoch` |
| Overridable lifecycle | `OnNetworkSpawn()`, `OnNetworkPostSpawn()` (protected), `OnNetworkPreDespawn()`, `OnNetworkDespawn()`, `OnNetworkTick()`, `OnSimulationAuthorityChanged()` |
| Protected handoff hooks | `WriteHandoffState(NetWriter)`, `ReadHandoffState(NetReader)` |
| Protected advanced snapshot hooks | `WriteExtraSnapshot(NetWriter)`, `ReadExtraSnapshot(NetReader)` |
| Protected cross-entity request helper | `SendAuthorityFrom(NetworkObject source, string name, params object[] arguments)` on the target behaviour |

Attach behaviours to the network root. Override pairs consistently and keep matching prefab schemas. `WriteExtraSnapshot` is an advanced custom-state extension; most game state should start with variables/components rather than manual snapshot code.

`NetworkManager.LocalPlayer` can be null before spawn. Use `IsLocalPlayer` to distinguish the player from other owned objects. `ServerTime` estimates the server clock on a connected client. Call `Shutdown()` to end the session.

The native client checks `NetworkManager.ClientReplicaFilter` before creating a remote replica. Changing the filter does not remove existing replicas. On the shard, `ShardInboxBudgetMs` limits time spent draining incoming messages per frame. A single message can run past that budget.

## Replicated values and calls

```csharp
new NetworkVariable<int>(100); // Everyone reads; authority writes.

new NetworkVariable<float>(0f,
    NetworkVariableReadPermission.Everyone,
    NetworkVariableWritePermission.Owner);
```

Use `.Value` to read/write and `.OnValueChanged` for `(previous, current)` notifications. `Set(value)` and `Changed` are equivalent write/event surfaces currently present in source; the guides use the more NGO-familiar names.

```csharp
[Rpc(SendTo.Authority, InvokePermission = RpcInvokePermission.Owner)]
private void MoveRpc(Vector2 input, float yaw, bool jump) { }
```

See [variables](../guides/network-variables.md) for supported types and [RPCs](../guides/rpcs.md) for destinations, special session parameters, and generator constraints.

## Ownership and shard authority

- `OwnerSession` identifies the client that owns a gameplay object. Use `ChangeOwnership(session)` or `RemoveOwnership()` on an authoritative prop. The native player that represents a connection remains bound to that session.
- `SimulationShardId` identifies the shard simulating the object. `AuthorityEpoch` changes when simulation transfers. Use `HasAuthority` for gameplay checks.
- `NetworkManager.LocalShardId` identifies the local shard. `IsOriginShard` means it currently owns the origin. A repartition can change this, so persist a claim for one-time world setup.
- `SimulationWorker`, `LocalWorkerId` and `IsOriginAuthority` remain available for existing projects.

## Serialization

`NetWriter.Write(...)` and the corresponding `NetReader.ReadInt`, `ReadFloat`, `ReadBool`, `ReadString`, `ReadVector3`, and `ReadQuaternion` are used for paired handoff/custom snapshots. There are also lower-level identity/byte operations in [NetBuffer.cs](https://github.com/dannys0n/AtlasNetUnity/blob/main/Packages/com.atlasnet.unity/Runtime/NetBuffer.cs).

Manual serialization must have a matching read/write layout. The framework does not infer arbitrary object graphs or provide a public custom-struct serializer registration system.

## Built-in components

| Type | Purpose |
| --- | --- |
| [AttributedPredictedBehaviour](../components/attributed-predicted-behaviour.md) | Use named methods marked with [Replicate] and [Reconcile] for a custom predicted motor. |
| [NetworkAnimator](../components/network-animator.md) | Replicates Animator state, selected parameters and optional layer weights. |
| [NetworkBehaviour](../components/network-behaviour.md) | Base class for gameplay scripts that receive network callbacks, declare replicated fields or send RPCs. |
| [NetworkDiagnostics](../components/network-diagnostics.md) | Displays network traffic, round-trip time and the local replica count during Play Mode. |
| [NetworkInterestSource](../components/network-interest-source.md) | Sets the distance at which a native player receives nearby replicas. |
| [NetworkManager](../components/network-manager.md) | Configure startup, player spawning, registration and shard settings. |
| [NetworkObject](../components/network-object.md) | Gives a spawned prefab its network identity and tracks its owner and simulation shard. |
| [NetworkPrefabsList](../components/network-prefabs-list.md) | A ScriptableObject asset that registers the prefabs a NetworkManager can spawn. |
| [NetworkRigidbody](../components/network-rigidbody.md) | Runs 3D physics on the transform writer and keeps remote bodies kinematic by default. |
| [NetworkSimulator](../components/network-simulator.md) | Adds delay, jitter and selective transform loss to incoming client messages after transport. |
| [NetworkTransform](../components/network-transform.md) | Choose transform writers, axes, send thresholds and interpolation. |
| [NetworkTransportProvider](../components/network-transport-provider.md) | ScriptableObject factory for a message transport used by a custom backend. |
| [PredictedBehaviour](../components/predicted-behaviour.md) | Base class for custom movement that predicts owner input and replays unacknowledged ticks after a server correction. |
| [PredictedCharacterController](../components/predicted-character-controller.md) | Predicts character movement on the owning client and reconciles it with the server simulation. |
| [AtlasNetTransport](../components/transport.md) | Set native and browser endpoints and client timeouts. |
| [WorldBackendProvider](../components/world-backend-provider.md) | ScriptableObject factory for a custom world backend. |

## Optional ticket admission

The default `Unity` admission handler accepts an empty player payload or the reserved spectator marker. For optional ticket checks, configure both UDP and WebSocket listeners with `admission: UnityTicket`. Deploy the updated module and Linux game server together. No extra Unity process runs.

A trusted issuer must authenticate the user, issue 32 fresh random bytes and store a short-lived string in AtlasNet StateStore `unity-tickets`. Use the lowercase hexadecimal ticket as the key and `player:<id>` or `spectator:<id>` as the value. IDs allow 1â€“128 ASCII letters, digits or -_.:@. Send the raw bytes in ConnectionData over a protected connection. Never log tickets. Use a new ticket for every attempt, including retries after spawn failure. An identity provider and ticket issuer are outside this sample.

Ingress asynchronously reads and conditionally deletes the matching record before placement. The gameplay shard receives the role and TicketUserId, never the ticket. It runs ConnectionApprovalCallback synchronously before creating the actor. Keep I/O out of this callback. Pending is supported in Editor Loopback only. Ingress rejection precedes the Unity callback. V1 clients receive a transport error or timeout, while the shard exposes gameplay denial text via OnConnectionRejected.

## Authenticated user identity

During approval, read `request.TicketUserId`. After approval, resolve the ID from the connection actor's `OwnerSession` or a framework-supplied RPC sender. Never accept a session ID supplied as a gameplay argument as proof of identity.

```csharp
// On the server, starting in the connection actor's OnNetworkSpawn.
if (!manager.TryGetUserId(actor.OwnerSession, out var userId))
    return;

// Use userId for a server-side account lookup.
```

The ID follows ticketed players and spectators in private shard handoff data. The source stops resolving it during extraction and resumes on rollback. The destination can resolve it on committed spawn, without another login or connection callback. Deploy the same server build to all shards before enabling ticketed transfers.

The lookup returns `false` and an empty string on clients, in Editor Loopback, for guests, after revocation or removal, and on shards without the active connection actor. A ghost or a separately owned object on another shard does not carry the ID. Keep account IDs out of replicated variables and logs.
