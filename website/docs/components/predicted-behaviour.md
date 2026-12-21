---
title: PredictedBehaviour
description: "Base class for custom movement that predicts owner input and replays unacknowledged ticks after a server correction."
---

Base class for custom movement that predicts owner input and replays unacknowledged ticks after a server correction.

Derive from `PredictedBehaviour<TInput, TState>` on a [NetworkObject](./network-object.md). Both types must be unmanaged and implement `IPredictionData`. For a ready-made motor, use [PredictedCharacterController](./predicted-character-controller.md).

## Inspector

| Setting | Default | Effect |
| --- | --- | --- |
| Visual Root | None | Direct child containing presentation objects. Keep simulation on the root. |
| Smooth Owner Visuals | On | Smooth corrections on the assigned child. Requires Visual Root. |
| Interpolate Remote Copies | On | Buffer received server poses on spectators. |

## Advanced

| Setting | Default | Effect |
| --- | --- | --- |
| State Send Interval (Ticks) | 1 | Publish a snapshot every 1–30 ticks. Input and simulation still run each tick. |
| Owner Correction Snap Distance | 2 units | Snap larger corrections instead of easing the visual child. |
| Interpolation Buffer (Ticks) | 2 | Delay spectator poses by at least two snapshot intervals. |
| Snap on Large Movement | Off | Skip spectator smoothing across a large position change. |
| Snap Distance | 5 units | Threshold between consecutive spectator positions. |

## Motor callbacks

| Override | Responsibility |
| --- | --- |
| `ReadInput()` | Return buffered owner intent for one tick. |
| `SanitizeInput(input)` | Clamp values before simulation. Defaults to the supplied input. |
| `GetMissingInput()` | Return fallback intent when needed. Defaults to a zero-initialized input. |
| `SimulateTick(input, deltaTime)` | Advance the motor by one tick. Guard one-time effects with `!IsReplaying`. |
| `CaptureReconcileState()` | Return additional state needed to resume simulation. |
| `ApplyReconcileState(state)` | Restore that state. This can run before `OnPredictionSpawn()`. |

Use `OnPredictionSpawn()` and `OnPredictionDespawn()` for setup and cleanup. The base class owns the network lifecycle. Inspect `ReconciliationCount` and `LastReplayedTicks` when [testing prediction](../guides/prediction.md).

[View PredictedBehaviour source](https://github.com/dannys0n/AtlasNetUnity/blob/main/Packages/com.atlasnet.unity/Runtime/PredictedBehaviour.cs)
