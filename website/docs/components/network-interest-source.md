---
title: NetworkInterestSource
description: "Sets the distance at which a native player receives nearby replicas."
---

Sets the distance at which a native player receives nearby replicas.

**Placement** — Add to the root of the registered **Default Player Prefab**. The native shard reads the enabled component at startup. Restart the shards after changing the prefab.

## Inspector

| Setting | Default | Minimum | Effect |
| --- | --- | --- | --- |
| Radius | 8 units | 0.01 | Entry distance for a new replica |
| Exit Padding | 1 unit | 0 | Extra distance before removing an existing replica |

Read the effective values through `Radius` and `ExitPadding`. Both must be finite.

## Example

With the defaults, approach an entity from 10 units away. It enters interest at 8 units. Move back to 8.5 units and the existing replica stays visible. Beyond 9 units it can leave interest. Other backend visibility rules still apply.

## Related settings

**Shard Ghost Halo Radius** on [NetworkManager](./network-manager.md#shard-settings) controls server replicas independently. To check ownership during a crossing, see [interest and handoffs](../guides/interest-handoffs.md).

[View NetworkInterestSource source](https://github.com/dannys0n/AtlasNetUnity/blob/main/Packages/com.atlasnet.unity/Runtime/NetworkInterestSource.cs)
