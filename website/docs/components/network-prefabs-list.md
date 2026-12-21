---
title: NetworkPrefabsList
description: "A ScriptableObject asset that registers the prefabs a NetworkManager can spawn."
---

A ScriptableObject asset that registers the prefabs a NetworkManager can spawn.

## Create a list

1. In the Project window, choose **Create → AtlasNet → Network Prefabs List**.
2. Drag saved prefab assets with a root [NetworkObject](./network-object.md) into **Network Prefabs**.
3. Assign the asset to **Network Prefabs Lists** on [NetworkManager](./network-manager.md).
4. For automatic player spawning, assign a registered player to **Default Player Prefab** too.

## Inspector and API

| Member | Default | Meaning |
| --- | --- | --- |
| Network Prefabs | Empty | Spawnable prefab references. A list can be shared between managers. |
| `Prefabs` | Read-only view | Enumerate registered assets as `IReadOnlyList<NetworkObject>`. |

```csharp
foreach (var prefab in list.Prefabs)
    Debug.Log($"{prefab.name}  {prefab.PrefabId}");
```

## Check a missing prefab

Compare the **Prefab ID** on the client and server. Preserve the asset's Unity metadata and rebuild both targets after changing registrations. A scene instance cannot replace the prefab asset.

[View NetworkPrefabsList source](https://github.com/dannys0n/AtlasNetUnity/blob/main/Packages/com.atlasnet.unity/Runtime/NetworkPrefabsList.cs)
