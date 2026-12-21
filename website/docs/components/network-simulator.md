---
title: NetworkSimulator
description: "Adds delay, jitter and selective transform loss to incoming client messages after transport."
---

Adds delay, jitter and selective transform loss to incoming client messages after transport.

**Placement** — Attach to [NetworkManager](./network-manager.md) before connecting to AtlasNet in the Editor or a development build. The release client ignores this component.

## Inspector

| Setting | Default | Range | Effect |
| --- | --- | --- | --- |
| Delay Ms | 100 | 0–2000 ms | Base delay before processing a queued message |
| Jitter Ms | 0 | 0–500 ms | Random offset between minus and plus this value |
| Transform Loss Percent | 0 | 0–100% | Chance of dropping an eligible standalone transform update |

Lifecycle messages and teleports are protected from simulated loss. Delivery stays in queue order. The simulator does not delay outgoing traffic or emulate a transport handshake.

## Test movement

1. Join a running cluster with a development client. Start with all three settings at zero.
2. Set **Delay Ms** to 100 and **Jitter Ms** to 20. Watch a remote character change direction.
3. Add 5% transform loss and compare [NetworkTransform](./network-transform.md) with interpolation on and off.

Read `Pending` for queued messages. At 4,096 queued messages another enqueue throws an exception. Reduce the delay or message rate if the queue keeps growing.

Disabling the component releases queued packets on the next poll. Disconnecting clears the queue.

[View NetworkSimulator source](https://github.com/dannys0n/AtlasNetUnity/blob/main/Packages/com.atlasnet.unity/Runtime/NetworkSimulator.cs)
