# Developer Reference

Open **Scenes/DeveloperReference** and expand the single root in the Hierarchy. Select a numbered object and double-click a script in its Inspector to read the example. All objects are inactive by design. Pressing Play starts no session. Use Starter Kit for a playable example.

| Select | Inspect | Open |
| --- | --- | --- |
| 01 Session and diagnostics | AtlasNetManager prefab, NetworkManager, AtlasNetTransport, NetworkDiagnostics, NetworkSimulator | SessionExamples for local startup, joining and shutdown |
| 02 Gameplay snippets | NetworkObject and four behaviours on the same root | LifecycleExamples, ReplicatedState, RpcExamples and SpawnExamples |
| 03 Transform and animation | NetworkTransform with separate writers and NetworkAnimator with a Wave trigger | Inspect the animator controller and its parameters |
| 04 Server physics | Rigidbody, NetworkRigidbody and server-written position and rotation | Compare both transform writers with 03 |
| 05 Interest and worker handoff | NetworkInterestSource and authority-only state | HandoffState for transferring a cooldown between workers |
| 06 Predicted character | CharacterController and PredictedCharacterController | Inspect the direct child assigned to Visual Root |
| 07 Custom prediction | A custom motor with no NetworkTransform | PredictionExamples for [Replicate], [Reconcile], input and state serialization |

Select **ReferencePrefabs.asset** in the Project window to see how each NetworkObject is registered. These inactive examples are for inspection. Copy the relevant method and its dependencies into your own active prefab. Register the same prefab on clients and shards.

## Short calls

Inside a NetworkBehaviour, supply the actual heading in degrees and the movement input from your controls to the motor on 06.

```csharp
if (IsOwner)
    GetComponent<PredictedCharacterController>().SetInput(move, yaw);
```

On 03 the Animator uses a server writer. Use the network component for trigger events. The controller illustrates parameter wiring only and contains no animation clips.

```csharp
if (HasAuthority)
    GetComponent<NetworkAnimator>().SetTrigger("Wave");
```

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

Transport capability and interest behavior depend on the backend. Editor Loopback cannot reproduce cross-worker handoffs.
