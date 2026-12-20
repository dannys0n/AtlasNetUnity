# Developer Reference

Browse **Prefabs** directly or open **Scenes/DeveloperReference** and expand the single root in the Hierarchy. Every topic, including Advanced, has its own prefab. Select a numbered object and double-click a script in its Inspector to read the example. All objects are inactive by design. Pressing Play starts no session. Use Starter Kit for a playable example.

| Select | Inspect | Open |
| --- | --- | --- |
| 01 Session and diagnostics | AtlasNetManager prefab, NetworkManager, AtlasNetTransport, NetworkDiagnostics, NetworkSimulator | SessionExamples for local startup, joining and shutdown |
| 02 Gameplay snippets | NetworkObject and four behaviours on the same root | LifecycleExamples, ReplicatedState, RpcExamples and SpawnExamples |
| 03 Transform and animation | NetworkTransform with separate writers and NetworkAnimator with a Wave trigger | AnimationExamples for setting and cancelling a trigger |
| 04 Server physics | Rigidbody, NetworkRigidbody and server-written position and rotation | Compare both transform writers with 03 |
| 05 Interest and worker handoff | NetworkInterestSource and authority-only state | HandoffState for transferring a cooldown between workers |
| 06 Predicted character | CharacterController and PredictedCharacterController | Inspect the direct child assigned to Visual Root |
| 07 Custom prediction | A custom motor with no NetworkTransform | PredictionExamples for [Replicate], [Reconcile], input and state serialization |
| 08 Connection management | Approval, rejection reasons and spawn placement | ConnectionManagement |
| 09 Advanced replication | Read/write permissions, three RPC delivery modes and paired snapshot serialization | AdvancedReplication |
| 10 Spatial networking | Native client replica admission and cross-entity authority RPCs | ReplicaFiltering on the parent and SpatialNetworking on the child |
| 11 Networking utilities | Local and estimated server clocks, peer capabilities, metrics and named messaging | NetworkingUtilities |
| Advanced | Separate backend and transport provider assets | ProviderExamples and the scripts under Advanced |

01 is a variant of the framework manager. It contains the sample registry, diagnostics, simulator and startup examples. Topics 08, 10, 11 and Advanced use the active NetworkManager.Singleton. Enable a manager first when trying those snippets. Topic 10 nests the separate Cross-entity authority prefab. Only the eight spawnable NetworkObject prefabs belong in the registry.

Select **ReferencePrefabs.asset** in the Project window to see how each NetworkObject is registered. These inactive examples are for inspection. Copy the relevant method and its dependencies into your own active prefab. Register the same prefab on clients and shards.

## Short calls

Inside a NetworkBehaviour, supply the actual heading in degrees and the movement input from your controls to the motor on 06.

```csharp
if (IsOwner)
    GetComponent<PredictedCharacterController>().SetInput(move, yaw);
```

## Inspect the component settings

**02 Gameplay snippets** — Select NetworkObject. Synchronize Transform supplies the initial root pose for a native replica. Turn it off for an object that supplies its own placement. NetworkTransform channels still apply independently. During play, compare Is Owned By Server (no client owner) with Has Simulation Authority (this worker runs the object). Is Ghost identifies another worker’s copy on a server.

**03 Transform and animation** — The root has separate position and rotation writers. Expand Advanced for compression, send cadence and interpolation tuning. In NetworkAnimator, Wave is checked and LocalPreview is unchecked. The Overlay layer demonstrates weight synchronization. This controller contains no animation clips. Open AnimationExamples on this prefab for the writer check and both trigger operations. SetTrigger and ResetTrigger accept a name or a hash.

ResetTrigger clears a pending trigger. It cannot rewind an animation already playing. Trigger events are never replayed from a late-join snapshot. AtlasNet automatically skips parameters while an animation curve controls them, even when their Inspector checkbox is enabled. Layer states still synchronize.

**04 Server physics** — Compare the two server writers with 03. Use Configure NetworkTransform for Rigidbody if setting up a new root. Auto Update Kinematic State follows authority. Auto Set Kinematic On Despawn parks the body when pooled. With automatic updates disabled you must restore the desired mode on reuse.

**05 Interest and worker handoff** — Copy NetworkInterestSource onto the registered player prefab root. This inactive example alone changes nothing. With the example settings a replica enters at 8 units and leaves beyond 9. Use the updated UnityShard module on every worker. Editor loopback has one local player and cannot demonstrate cross-worker filtering.

Use the session and entity identifiers supplied by your gameplay code to look up a local replica or inspect transport metrics.

```csharp
if (NetworkManager.TryGet(entityId, out var replica))
    Debug.Log(replica.SimulationWorker);

if (NetworkManager.TryGetPeerMetrics(session, out var bytesSent, out var ping))
    Debug.Log($"{bytesSent} bytes sent, {ping} ms");
```

## Choosing a pattern

- **Replicated state** gives late joiners the current value. Read it on spawn and subscribe to later changes.
- **RPCs** represent events. Validate requests on the simulation authority. Restrict cosmetic multicast to harmless presentation.
- **Handoff state** preserves simulation details when responsibility moves between workers. Use a replicated value for anything a client must display.
- **Prediction** can replay the same input. Keep one-shot effects outside replay. Choose one motor per root and test corrections against a real shard.

### 01 · Manager and transport

Under **Prefab Settings**, keep Force Same Prefabs enabled and register the Default Player Prefab in Network Prefabs Lists. The native shard creates the admission actor automatically. **AtlasNet Settings** contains shard processing and backend overrides. **Editor Testing** controls loopback only.

The manager shows its required **Network Transport** component. Configure **Connection Data** there. For local Soccer use the server host and UDP port 5919. Enable **Override WebSocket Endpoint** for a browser listener on port 5921. For HTTPS hosting, select **Use Secure WebSockets** and supply the TLS proxy host, optional path and port (typically 443). The component configures the client destination only.

See `SessionExamples.ConnectWithWebEndpoint`. A browser override takes precedence over shared connection data, including a destination provided at runtime. Call `ClearWebSocketEndpoint()` before joining to return to the shared destination. Leave the override off for QR links that supply their own WebSocket address.

Transport capability and interest behavior depend on the backend. Editor Loopback cannot reproduce cross-worker handoffs.

## Trying the snippets

- **08** Enable Connection Approval and assign one handler before startup on each admission shard. Toggle Accepting Players off to exercise rejection. The server receives the policy reason through OnConnectionRejected. Read DisconnectReason inside OnClientDisconnectCallback on the client. Editor Loopback receives the exact message. Native clients receive the transport error, possibly before assignment of a session ID. This example gates maintenance only. Never treat the payload or spectator flag as proof of identity.
- **09** Use the same snapshot field order and types on both ends. The extra snapshot illustrates serialization, not an independent update schedule. RPC delivery is a request subject to transport capabilities.
- **10** Add ReplicaFiltering to a scene object before connecting. Filtering native replica creation does not reduce server traffic. Call HitFrom on a target from a server-authoritative source in the same world. The target worker validates the interaction. Use a multi-shard deployment to test routing.
- **11** Call InspectPeer with the peer's SessionId. ServerTime is an estimate on clients. A capability mask of zero means no features were reported. SendLocalTick demonstrates named messaging only in Editor Loopback. Native shards currently use entity RPCs for this purpose.

## Advanced providers

Select the Advanced object, then inspect its two ScriptableObject references.

1. **Reference Backend** creates a NativeShardBackend subclass with a replica removal hook. Disable Editor Loopback and assign the asset to Backend Override before starting a native session, or call ConfigureBackend before startup. The native backend still needs its normal deployment.
2. **Reference Transport** creates a one-peer echo adapter. TestEcho demonstrates creation, polling, receipt and disposal without a session. The adapter has no sockets, advertises only reliable ordered delivery and is intended for a single test message. It does not replace the native transport. A custom backend must explicitly consume a NetworkTransportProvider to use its IMessageTransport.

The examples are independent. Copying one never requires enabling the whole reference scene.

## 08 · Optional ticket admission

The default `Unity` admission handler accepts an empty player payload or the reserved spectator marker. For optional ticket checks, configure both UDP and WebSocket listeners with `admission: UnityTicket`. Deploy the updated module and Linux game server together. No extra Unity process runs.

A trusted issuer must authenticate the user, issue 32 fresh random bytes and store a short-lived string in AtlasNet StateStore `unity-tickets`. Use the lowercase hexadecimal ticket as the key and `player:<id>` or `spectator:<id>` as the value. IDs allow 1–128 ASCII letters, digits or -_.:@. Send the raw bytes in ConnectionData over a protected connection. Never log tickets. Use a new ticket for every attempt, including retries after spawn failure. An identity provider and ticket issuer are outside this sample.

Ingress asynchronously reads and conditionally deletes the matching record before placement. The gameplay shard receives the role and TicketUserId, never the ticket. It runs ConnectionApprovalCallback synchronously before creating the actor. Keep I/O out of this callback. Pending is supported in Editor Loopback only. Ingress rejection precedes the Unity callback. V1 clients receive a transport error or timeout, while the shard exposes gameplay denial text via OnConnectionRejected.

Enable Require Ticket on the deciding server and call JoinWithTicket on the client. Leave it disabled for Editor Loopback.
