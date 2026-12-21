---
title: NetworkDiagnostics
description: "Displays network traffic, round-trip time and the local replica count during Play Mode."
---

Displays network traffic, round-trip time and the local replica count during Play Mode.

**Placement** — Add to the [NetworkManager](./network-manager.md) GameObject. The Inspector is read-only.

## Readings

| Inspector | Property | Meaning |
| --- | --- | --- |
| Client traffic in | `ReceivedKiBPerSecond` | Received bytes per second divided by 1024 |
| Client traffic out | `SentKiBPerSecond` | Sent bytes per second divided by 1024 |
| Round Trip | `RoundTripMilliseconds` | Peer latency in milliseconds. Returns `-1` when unavailable. |
| Local Replicas | `Replicas` | Objects currently spawned on this instance |

Traffic and round-trip readings update after at least one second of elapsed real time. Replica count reads the manager directly. A local count can fall as entities leave [interest](./network-interest-source.md).

## Display ping

```csharp
float ping = diagnostics.RoundTripMilliseconds;
string label = ping < 0 ? "Unavailable" : $"{ping:F0} ms";
```

Use a connected client for this check. The Round Trip field depends on the backend providing peer metrics.

[View NetworkDiagnostics source](https://github.com/dannys0n/AtlasNetUnity/blob/main/Packages/com.atlasnet.unity/Runtime/NetworkDiagnostics.cs)
