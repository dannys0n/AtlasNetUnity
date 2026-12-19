---
title: Sample scenes
description: Choose a sample by feature and test environment.
---

In Package Manager, import **00 Shared** and then the examples you want from **AtlasNet Unity → Samples**. Open scenes under `Assets/Samples/AtlasNet Unity/`.

| Sample | What to try |
| --- | --- |
| **01 Client Authority** | Owner input and movement, a replicated counter, and an RPC-driven effect |
| **03 ServerAuthority** | Send input to authoritative movement while keeping aim responsive locally |
| **04 Physics** | Apply an impulse to a server-simulated Rigidbody and replicate its pose |
| **05 InterestAndScale** | Observe movement with an adjustable entity count. Use a multi-shard deployment for actual cross-worker testing |
| **06 AnimatorSync** | Trigger a wave and study the Animator replication setup |
| **09 Client Prediction** | Compare a built-in predicted character controller with a custom dash motor in URP |
| **Native Soccer** | Connect Windows and browser clients to a real AtlasNet world and inspect shard boundaries from the Remote Manager |

Check each scene's **Editor Loopback** setting before starting. When you need remote peers, use matching scenes, prefab lists, and package revisions on the shard player and clients. The [deployment tutorial](../deployment/native-soccer.md) uses Native Soccer as the complete example.
