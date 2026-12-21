---
title: NetworkTransform
description: Choose transform writers, axes, send thresholds and interpolation.
---

Replicates position, rotation and optional scale. Add it beside the root `NetworkObject`. **Target** defaults to the root transform and can point to a child.

## Axis to Synchronize

| Channel | Enabled axes | Authority | Change threshold |
| --- | --- | --- | --- |
| Position | X, Y, Z | Server | 0.001 units |
| Rotation | X, Y, Z | Owner | 0.1 degrees |
| Scale | Disabled | Server when enabled | 0.001 local scale units |

Each channel has one writer. The other replicas receive its changes. Thresholds compare against the last value sent. Set both position and rotation to **Server** for a server-simulated Rigidbody.

## Configurations

| Setting | Default | Effect |
| --- | --- | --- |
| Use Unreliable Deltas | On | Use sequenced delivery for changing transform state. |
| In Local Space | Off | Sync position and rotation relative to the parent. Match the hierarchy across peers. Scale is always local. |
| Interpolate | On | Buffer received poses on joined clients. Disable to inspect the raw updates. |
| Slerp Position | Off | Use spherical interpolation instead of a straight line between positions. |

## Advanced

| Setting | Default | Effect |
| --- | --- | --- |
| Send Interval (Ticks) | 1 | Check changes every 1–30 network ticks. |
| Interpolate Owner | On | Buffer incoming server poses on the controlling client too. |
| Interpolation Buffer (Ticks) | 3 | Requested display delay. Minimum effective delay is two send intervals. |
| Snap on Large Move | Off | Skip smoothing across a large received position change. |
| Snap Distance | 5 units | Distance between consecutive received positions that triggers a snap. |
| Compact Deltas | Off | Pack only changed channels in native updates. Match builds across peers. |
| Use Quaternion Compression | Off | Encode normalized quaternion components as four signed 16-bit values. |
| Use Half Float Precision | Off | Reduce position and scale precision. Keep full precision for large coordinates. |

### Calculate display delay

```text
delay in seconds = max(buffer ticks, 2 × send interval ticks) / tick rate
```

At 30 Hz the defaults add **100 ms** of display delay. Sending every two ticks raises the minimum to **133 ms**, even with the buffer set to one tick. This excludes network transit time.

## Teleport

```csharp
public void Teleport(Vector3 position, Quaternion rotation, Vector3 scale)
```

Call on the simulation authority. Only enabled server-written channels change. With the defaults, teleport updates position and leaves the owner's rotation alone. Calling without authority or without a server-written channel throws `InvalidOperationException`.

See [movement examples](../guides/movement.md) and [physics setup](../guides/physics-animation.md).

[View NetworkTransform source](https://github.com/dannys0n/AtlasNetUnity/blob/main/Packages/com.atlasnet.unity/Runtime/NetworkTransform.cs)
