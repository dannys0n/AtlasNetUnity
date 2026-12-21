---
title: PredictedCharacterController
description: "Predicts character movement on the owning client and reconciles it with the server simulation."
---

Predicts character movement on the owning client and reconciles it with the server simulation.

**Placement** — Put this component, a CharacterController and a NetworkObject on the player root. Give the predicted motor sole control of the root pose. Assign a direct child as **Visual Root** for smoothing.

## Movement

| Setting | Default | Units |
| --- | --- | --- |
| Walk Speed | 5 | Units per second |
| Sprint Speed | 8 | Units per second |
| Jump Height | 1.2 | Units |
| Gravity | 24 | Downward acceleration in units per second squared |

See [PredictedBehaviour](./predicted-behaviour.md#inspector) for the inherited prediction and interpolation settings.

## SetInput

```csharp
public void SetInput(Vector2 move, float yaw, bool sprint = false, bool jump = false)
```

| Parameter | Meaning |
| --- | --- |
| `move` | Local strafe and forward axes. Magnitude is clamped to one. |
| `yaw` | Absolute world heading in degrees. |
| `sprint` | Hold to use Sprint Speed. |
| `jump` | Press once. The next input read consumes the request. |

Calls from non-owners are ignored. Send zero movement when the player releases the controls.

```csharp
// From the owner's input script, face east and move forward.
motor.SetInput(Vector2.up, 90f, sprint: true);
```

Import [Client Prediction](../getting-started/samples.md) for a working input source.

[View PredictedCharacterController source](https://github.com/dannys0n/AtlasNetUnity/blob/main/Packages/com.atlasnet.unity/Runtime/PredictedCharacterController.cs)
