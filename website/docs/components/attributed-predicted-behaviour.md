---
title: AttributedPredictedBehaviour
description: "Use named methods marked with [Replicate] and [Reconcile] for a custom predicted motor."
---

Use named methods marked with `[Replicate]` and `[Reconcile]` for a custom predicted motor.

Derive from `AttributedPredictedBehaviour<TInput, TState>`. The data requirements and [Inspector settings](./predicted-behaviour.md#inspector) match PredictedBehaviour. This class adds no settings.

## Required methods

| Member | Role |
| --- | --- |
| `ReadInput()` | Override to supply the next input. |
| `[Replicate] void Move(TInput input, float deltaTime)` | Simulate one tick, including replays. |
| `CaptureReconcileState()` | Override to capture additional simulation state. |
| `[Reconcile] void Restore(TState state)` | Apply the authoritative state. |

## Example

Inside a motor with input type `MoveInput` and state type `MotorState`, the two attributed methods replace the simulation and restore overrides.

```csharp
[Replicate]
private void Move(MoveInput input, float deltaTime)
{
    velocity = input.Direction * speed;
    transform.position += velocity * deltaTime;
}

[Reconcile]
private void Restore(MotorState state)
{
    velocity = state.Velocity;
}
```

## Binding errors

Define exactly one instance method per attribute across the inheritance chain. Each must return `void` and use the exact parameter types shown above. Static methods, generic callbacks and combinations with `[Rpc]` fail binding.

See [custom prediction](../guides/prediction.md#write-a-custom-motor) for the override-based alternative.

[View AttributedPredictedBehaviour source](https://github.com/dannys0n/AtlasNetUnity/blob/main/Packages/com.atlasnet.unity/Runtime/AttributedPredictedBehaviour.cs)
