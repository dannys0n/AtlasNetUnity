# Get started with AtlasNet Unity

Install `com.atlasnet.unity` from the package Git URL in the repository README. Import only the samples you want. Each includes its own assets.

## Browse the API

Import **Developer Reference** and browse **Prefabs** by topic, or open **Scenes/DeveloperReference**. Expand the inactive root to inspect components and attached C# examples. The sample README indexes eleven topics and the separate advanced provider section. The scene does not start a session.

## Run locally in Play Mode

Open **Starter Kit → Scenes → StarterKit** and press Play. The manager prefab enables **Editor Testing → Editor Loopback → Start Automatically**. Clear **Start Automatically** to call `StartHost()` yourself. It runs one in-process host for gameplay, spawning, and RPC iteration without WSL, Docker, or a native process. Player builds ignore that switch. Use AtlasNet to test remote clients, spatial interest, and handoffs.

## Connect to an AtlasNet world

1. Drag `Packages/AtlasNet Unity/Runtime/AtlasNetManager.prefab` into your scene. Leave **Backend Override** empty for the built-in native adapter and turn off **Editor Loopback** for remote Play Mode tests.
2. Register the same network prefabs on the clients and the shard player builds. A Unity shard launched by AtlasNet starts as a server using the IPC arguments supplied by the shard module.
3. Set **Address** and **Port** on **AtlasNet Transport** to the AtlasNet client endpoint, then call `StartClient()`. The bundled Windows client uses UDP. Browser builds share that destination by default. Enable **Override WebSocket Endpoint** for a separate browser host, path or port. For HTTPS pages select **Use Secure WebSockets** and configure a TLS listener or proxy. See Developer Reference 01. Configure listeners in the AtlasNet deployment.

The AtlasNet adapter currently supports the Unity shard connection, entity lifecycle, transform and Animator replication, variables, and routed entity RPCs. Named messages and client-requested spawning remain unavailable with this adapter.

## What gameplay code looks like

`NetworkObject` holds a stable runtime `AtlasNet.EntityId`, a separate prefab ID, and a controlling `SessionId`. Attach `NetworkBehaviour` components on the same GameObject as `NetworkObject`. Create a **Network Prefabs List** asset through **Create > AtlasNet > Network Prefabs List**, add the root `NetworkObject` prefabs to it, and assign one or more of these assets to **Network Prefabs Lists** on `NetworkManager`. A list can be shared by multiple managers. Assign **Player Prefab** separately to spawn one player for each joined session; that prefab must also appear in an assigned list. The prefab ID is generated from the saved asset rather than entered by hand; gameplay code can spawn a registered prefab by reference. Native player admissions require a registered Player Prefab. Loopback may run without one. By default, players spawn at the prefab's position; the sample sets `PlayerSpawnPosition` to spread them apart.

```csharp
public sealed class ExampleAction : NetworkBehaviour
{
    private readonly NetworkVariable<int> count = new NetworkVariable<int>(0);

    public void RequestAction()
    {
        if (IsOwner) ApplyActionRpc();
    }

    [Rpc(SendTo.Authority)]
    private void ApplyActionRpc()
    {
        count.Value++; // Persistent authority-written state.
        ShowEffectRpc();
        AcknowledgeRpc(count.Value);
    }

    [Rpc(SendTo.Observers)] private void ShowEffectRpc() { /* transient visual */ }
    [Rpc(SendTo.Owner)] private void AcknowledgeRpc(int count) { /* controlling client */ }
}
```

The `[Rpc(SendTo.X)]` attribute identifies the destination. Its method name must end in `Rpc`, as in NGO. Call an attributed method directly; the package's Editor IL post-processor changes that call into a send during compilation. The method body runs on local delivery or when the RPC is received. AtlasNet discovers handlers when the object spawns, derives stable method IDs from their signatures, serializes supported arguments, checks the destination and sender, then invokes the handler on the receiving instance. `SendTo.Authority` goes from the controlling client to the entity's current simulation authority (the server in this demo); local authority may invoke it too. `SendTo.Observers` goes from the server to observing clients; `SendTo.Owner` goes to the controlling client. `SendTo.Everyone` executes locally and reaches the server and observing clients. A client may invoke it if `InvokePermission` is `Owner` (for its own object) or `Everyone` (for an observed object); it defaults to `Everyone`, as in NGO. The server relays client-originated calls without echoing them to the sender. Use `InvokePermission = RpcInvokePermission.Owner` for owner-only visual events. For an arbitrary observing session, use `[Rpc(SendTo.SpecifiedInParams)] private void NotifyRpc(SessionId target, int value)` and call `NotifyRpc(session, value)`. An authority handler may take a final `SessionId` populated with the sender; callers must supply a placeholder value for that parameter. Avoid overloading RPC handler names.

`IsOwner` tells client-side input and camera code whether it controls this object. `HasAuthority` tells simulation code whether it may write canonical gameplay state. These are different even in the local demo: a client can own its avatar while the server has authority over its persistent variables. `IsServer`, `IsClient`, and `IsHost` describe the process role, not the writer of a particular entity. `NetworkBehaviour` also exposes `NetworkManager` and `IsSpawned` for familiar access. The default local adapter accepts UDP and WebSocket through Unity Transport; reliable ordered is the default delivery, with unreliable delivery available for RPCs and named messages. A legacy TCP-only adapter is optional. RPC arguments currently support `int`, `uint`, `ulong`, `float`, `bool`, `string`, `Vector2`, `Vector3`, and `Quaternion`.

`NetworkVariable<T>` fields register automatically when the behaviour spawns; declare and initialize them on the behaviour. By default, the server writes and everyone reads. For owner-written aim or weapon selection, use `new NetworkVariable<Quaternion>(Quaternion.identity, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner)`. The server validates the controlling session, retains the current value, and relays it to other observers. `ReadPermission.Owner` limits snapshots and later updates to the owner and server. Current values are included in spawn snapshots for permitted late observers before `OnNetworkSpawn`. Subscribe to `OnValueChanged(previous, current)` for later updates; `Changed` remains an alias. Supported value types are `int`, `float`, `bool`, `string`, `Vector3`, and `Quaternion`. `Set(...)` and the `Value` setter are equivalent. The sample scenes use prefab references in their spawners; prefab IDs remain internal registration keys.

NetworkObject’s **Synchronize Transform** supplies the initial native replica root pose. NetworkTransform still applies its own channels and can buffer server-written movement even on the owner. Open **Advanced** for delivery, compression and interpolation tuning.

NetworkAnimator can reference a child Animator. Select which parameters to replicate and enable **Synchronize Layer Weights** for additional layers. The configured writer calls `NetworkAnimator.SetTrigger(name)` or `SetTrigger(hash)` for transient triggers. Call ResetTrigger with a name or hash to cancel a pending trigger. Curve-controlled parameters are excluded automatically. A local parameter can still cause a synchronized state transition. Use matching client and shard builds for layer weights and snapshots without a root pose.

For a server-simulated 3D physics object, place `NetworkObject`, `Rigidbody`, `NetworkTransform`, and `NetworkRigidbody` on the same GameObject (plus an appropriate Collider). Leave the prefab Rigidbody non-kinematic for dynamic physics. Set `NetworkTransform` to synchronize both position and rotation, with **Server** as both writers, and leave its target on the root. The server keeps the prefab's physics mode; client copies are kinematic and follow the replicated pose. Apply forces or impulses only on the server in `FixedUpdate` (or send client input intent to the server first). `NetworkRigidbody` does not replicate forces, velocity, or collision callbacks, and it does not add prediction. Remote collision responses are not authoritative; send gameplay effects from server collision events when needed. See Developer Reference 04 for automatic kinematic handling during authority changes and despawn.

The IL post-processor currently supports instance `void` RPC methods on non-generic `NetworkBehaviour` types, with no `try`/`catch` in the RPC body. Unsupported signatures produce a compile error. The receive dispatcher still uses reflection and has not yet been validated in an IL2CPP build; generated dispatch or explicit preservation rules may be needed before claiming AOT/player-build support. RPC weaving does not add prediction; local handoff and worker routing are separate runtime paths.

`UnityEngine` also defines an `EntityId` in this editor version, so qualify this package's type as `AtlasNet.EntityId` in code that imports both namespaces.

## Deploy Native Soccer to AWS

Import **Native Soccer** in Unity Package Manager, then open the AtlasNet Deployment window. The package supplies Soccer build-profile templates, Docker recipes, and Terraform configuration. On the first Terraform action the window copies missing configuration files into the project's `.atlasnet-deployment/terraform` directory. Existing local configuration and state stay in place.

Install the Unity build modules you need, AWS CLI, Terraform, kubectl, and Docker. Sign in with an AWS CLI profile and select the directory containing the AtlasNet Linux x64 runtime binaries. Build the Linux server, optionally build the Web client, then follow the deployment window through validation, cluster creation, and deployment. The native server binaries and AWS credentials are supplied separately.

## Sessions and diagnostics

The manager uses a transport on the same GameObject. For older scenes, select **Add AtlasNet Transport** to copy the legacy endpoint. Use `manager.NetworkTransport.SetConnectionData("localhost", 5919)` before connecting. **Run In Background** asks Unity to keep updating. Browsers can still throttle hidden tabs.

- **Connection Approval** requires one handler on every admission shard before startup. Assigning a handler also enables checks. See Developer Reference 08 for a complete example. The older Boolean `ConnectionApproval` delegate remains supported. Clear it before assigning `ConnectionApprovalCallback`.
- Set `Approved` to true to admit. A missing required handler, an exception or an undecided response fails closed. Position and Rotation override spawn defaults. AtlasNet identifies players by the manager's registered Player Prefab, so there is no per-request prefab hash.
- Editor Loopback supports `CreatePlayerObject = false` and `Pending`. Retain the response, set the decision on the Unity main thread and clear Pending last, before the loopback approval timeout (10 seconds by default). A synchronous denial throws from StartHost after notifying the client.
- Native admission requires an immediate decision and a player actor or the existing spectator role. Default Unity ingress accepts only an empty player payload or the reserved spectator marker. Other payloads can be rejected before Unity runs. Use OnConnectionRejected on the shard for policy text. Native clients see a handshake error or timeout in DisconnectReason. Approval does not authenticate users.
- Match **Protocol Version**, **Tick Rate** and registered prefabs across builds. **Force Same Prefabs** checks prefab IDs and the player assignment. Increment the protocol revision for incompatible scripts or encodings. The joining Unity client checks the session response before calling its connected callback. Older builds cannot enforce these checks. This is not a server security boundary.
- `NetworkManager.Singleton` selects the first initialized manager. Prefer an explicit reference for multiple worlds. Read `LocalPlayer` after its replica spawns. `IsLocalPlayer` excludes other owned objects. Native ingress creates one player. `SpawnAsPlayerObject` returns the existing player on its authority and cannot register additional native sessions.
- `LocalTime` counts simulation ticks. `ServerTime` estimates the last reporting shard's clock between session updates. Shards do not share a synchronized global clock.
- `NetworkHide(session)` and `NetworkShow(session)` control a remote replica. The client discards hidden updates. Use backend interest for bandwidth and permissions for sensitive data. A loopback host has no separate remote copy.
- Add **Network Diagnostics** for client throughput, round trip and replica counts. Add **Network Simulator** before connecting to delay incoming Unity signals in Play Mode or development clients. Loss affects individual transform updates only. These settings cannot reproduce transport handshake failures or bandwidth limits.
- Use `Shutdown()` to stop. For Linux workers with the default provider, the manager starts when the shard module supplies both IPC arguments. Custom providers own their own startup.

## Additional owned objects

A session can own a player and other entities, such as a vehicle. Call an authority RPC on the intended owned object. The admission shard checks the controlling session and routes the call to the current simulation shard, which checks ownership again. The receiver gets the original sender. Deploy matching Unity shard and client builds. Older servers cannot route secondary objects through this path.

Use `ClientReplicaFilter` to defer creation of remote replicas on a native-backed client. The callback receives the registered prefab, entity ID, and owner session. Returning false defers creation until a later snapshot. Locally owned objects and existing replicas are unaffected. Backend interest still determines what crosses the network.

**Shard Inbox Budget (ms)** limits time spent draining queued frames before simulation, with a default of 4 ms. A frame already being processed can exceed that time. Transport queues pause reads at capacity. This can increase latency during sustained overload.

## Choosing a transform setup

Use one writer per channel. The default split lets the server move a character while its owner turns to aim. For a server-driven object, set both writers to Server. Scale is local and disabled by default. Call `Teleport(position, rotation, scale)` on the simulation authority to snap server-written channels. Owner-written channels stay under owner control.

- Select X, Y and Z under each channel. Disabled axes keep their local values on the receiving object. Use matching prefab settings across peers.
- Thresholds control when changes trigger updates. Axis selection alone does not compress the packet. Compact Deltas omits unchanged channels. Half Float Precision reduces position and scale precision, and Quaternion Compression uses four signed 16-bit components. Snapshots retain full precision. Rebuild clients before enabling these options. Partial rotation uses Euler angles, so keep all axes enabled for tumbling objects.
- Interpolate Owner smooths received server movement on the controlling client. It does not predict input.

## Writing a predicted motor

Start with the Client Prediction sample and open PredictedDashController. For custom callbacks, derive from `AttributedPredictedBehaviour<TInput, TState>`. Both types must be unmanaged and implement `IPredictionData`.

1. Override `ReadInput()` to sample controls.
2. Mark one instance method `[Replicate] void Move(TInput input, float deltaTime)`. Use the supplied step for simulation, including replay.
3. Override `CaptureReconcileState()` to capture all state that affects future movement.
4. Mark one instance method `[Reconcile] void Restore(TState state)` to restore that state before replay.

AtlasNet schedules the callbacks on its prediction timeline. Avoid sending RPCs or playing one-shot effects inside replayable movement. Existing `PredictedBehaviour<TInput, TState>` overrides still work. Use one approach per motor and avoid adding NetworkTransform to the same target.

## Optional ticket admission

The default `Unity` admission handler accepts an empty player payload or the reserved spectator marker. For optional ticket checks, configure both UDP and WebSocket listeners with `admission: UnityTicket`. Deploy the updated module and Linux game server together. No extra Unity process runs.

A trusted issuer must authenticate the user, issue 32 fresh random bytes and store a short-lived string in AtlasNet StateStore `unity-tickets`. Use the lowercase hexadecimal ticket as the key and `player:<id>` or `spectator:<id>` as the value. IDs allow 1–128 ASCII letters, digits or -_.:@. Send the raw bytes in ConnectionData over a protected connection. Never log tickets. Use a new ticket for every attempt, including retries after spawn failure. An identity provider and ticket issuer are outside this sample.

Ingress asynchronously reads and conditionally deletes the matching record before placement. The gameplay shard receives the role and TicketUserId, never the ticket. It runs ConnectionApprovalCallback synchronously before creating the actor. Keep I/O out of this callback. Pending is supported in Editor Loopback only. Ingress rejection precedes the Unity callback. V1 clients receive a transport error or timeout, while the shard exposes gameplay denial text via OnConnectionRejected.
