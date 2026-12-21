---
title: NetworkAnimator
description: "Replicates Animator state, selected parameters and optional layer weights."
---

Replicates Animator state, selected parameters and optional layer weights.

**Placement** — Add beside the root NetworkObject. Assign the intended child Animator and use matching controllers on every peer.

## Inspector

| Setting | Default | Effect |
| --- | --- | --- |
| Animator | Automatic | Finds a child Animator when unassigned. Assign explicitly if several exist. |
| Authority Mode | Server | Choose Owner for owner-driven presentation. |
| Send Interval (Ticks) | 1 | How often to check for changes. |
| Synchronize Layer Weights | Off | Include layer weights in updates. |
| Parameters to Synchronize | No manual exclusions | Uncheck local-only parameters. Curve-controlled parameters are excluded. |

## Triggers

| Method | Effect |
| --- | --- |
| `SetTrigger(string name)` or `SetTrigger(int hash)` | Set a trigger on the selected writer and replicate the event. |
| `ResetTrigger(string name)` or `ResetTrigger(int hash)` | Cancel a pending trigger. Does not rewind a playing state. |
| `IsParameterSynchronized(int hash)` | Check whether a parameter participates in replication. |

```csharp
int reload = Animator.StringToHash("Reload");
if (networkAnimator.IsParameterSynchronized(reload))
    networkAnimator.SetTrigger(reload);
```

Call after spawn on the selected writer. An unspawned component or wrong writer throws `InvalidOperationException`. An unknown trigger hash throws `ArgumentException`. Calling Unity’s `Animator.SetTrigger` directly skips the network trigger path. Late joiners receive current state rather than a replay of old triggers.

See [physics and animation](../guides/physics-animation.md) for local effects and authority checks.

[View NetworkAnimator source](https://github.com/dannys0n/AtlasNetUnity/blob/main/Packages/com.atlasnet.unity/Runtime/NetworkAnimator.cs)
