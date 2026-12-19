---
title: Samples
---

In Package Manager, choose **AtlasNet Unity → Samples** and import any example independently in a URP project.

| Sample | What to try |
| --- | --- |
| Starter Kit | Open Scenes/StarterKit and press Play. Move with WASD and inspect OwnerMovement. |
| Client Prediction | Use the same controls and compare PredictionInput with the owner-written motor. |
| Native Soccer | Import TMP Essential Resources and [deploy the game](../deployment/native-soccer.md) to test remote players and shard boundaries. |
| Developer Reference | Open Scenes/DeveloperReference, expand the root and select a topic. Double-click its scripts to see copyable C# examples. |

The first two examples start Editor Loopback automatically. No external server is required.

## Developer Reference

All objects stay inactive so you can inspect them without starting a session. Select **01 Session and diagnostics** for manager settings or **02 Gameplay snippets** for lifecycle callbacks, replicated values, RPCs and spawning. Topics **03–07** cover transforms, animation, physics, worker handoffs and two prediction approaches.

| Topic | What to inspect |
| --- | --- |
| 08 Connection management | Approval callbacks, session events and spawn selection |
| 09 Advanced replication | Variable permissions, RPC delivery modes and custom snapshot fields |
| 10 Spatial networking | Replica filtering on the parent and authority requests on the child |
| 11 Networking utilities | Estimated server time, tick rate, transport metrics and a local named message |

The **Advanced** section contains two independent provider examples. The custom backend extends the native adapter. The transport is a one-peer echo implementation invoked explicitly by the sample. Native AtlasNet does not automatically use a custom transport or support named messages. Open **ReferencePrefabs.asset** to inspect registration.

For a runnable starting point, use Starter Kit or Client Prediction.
