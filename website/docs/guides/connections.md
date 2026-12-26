---
title: Connect a client
description: Select a startup mode, configure a native or browser endpoint, and verify a connection.
---

Use **NetworkManager** to decide when to connect. **AtlasNetTransport** supplies the endpoint. A remote connection requires a running [AtlasNet deployment](../deployment/native-soccer.md) and matching prefab registrations on both sides.

## Choose a startup mode

Select the scene's NetworkManager and expand **Client Connection**. Set **Auto Connect on Startup** according to how players enter the game.

| Inspector value | C# value | When to use it |
| --- | --- | --- |
| Manual | `ClientStartup.Manual` | Show a login, address or role menu. Call `StartClient()` yourself. |
| Browser Only | `ClientStartup.BrowserOnly` | Let a hosted Web player join from a link. Native clients keep their menu. |
| All Clients | `ClientStartup.AllClients` | Start clients using the configured endpoint when the scene starts. |

**Editor Loopback** takes precedence in ordinary Play Mode. Disable it to test remote connections. **Connect Editor** on the Local tab overrides loopback for one run and connects to `127.0.0.1:5919`. Open a scene with one active NetworkManager first.

## Join from a native client

For a custom join button, keep startup on **Manual**. Attach this script to a GameObject, assign the scene manager and connect your button's **On Click** event to `JoinWorld.Join`.

```csharp
using AtlasNet;
using UnityEngine;

public sealed class JoinWorld : MonoBehaviour
{
    [SerializeField] private NetworkManager manager;
    [SerializeField] private string host = "127.0.0.1";

    public void Join()
    {
        if (manager.IsRunning || manager.UsesEditorLoopback) return;

        manager.ConfigureConnection(host, 5919);
        manager.StartClient();
    }
}
```

Use the local IPv4 address for another device on the same LAN. For a cloud deployment, use the native ingress host and port shown by the deployment window. Pass the host and port separately.

## Join from a browser

For a Web build served alongside its gateway, enable **Use Browser Host Address**. Choose **Browser Only** for automatic entry. The framework derives the endpoint from the page URL.

| Page URL | WebSocket endpoint |
| --- | --- |
| `http://192.168.1.20:8094/` | `ws://192.168.1.20:5921/` |
| `https://game.example/` | `wss://game.example/atlasnet` |
| `https://game.example:8443/play/` | `wss://game.example:8443/atlasnet` |

Append `?join=manual` to skip automatic connection. Native Soccer uses this to expose its role menu. Your own game must supply its own menu. If your gateway is on a different host, leave **Use Browser Host Address** disabled and set the WebSocket endpoint on AtlasNetTransport.

## Verify the connection

Check `manager.IsConnectedClient` before treating the player as connected. `IsRunning` alone can be true while the client is joining. If the connection succeeds but a player never appears, check [prefab registration](./prefabs-components.md#register-spawnable-prefabs) and the player spawn settings.

For authenticated joins, configure [ticket admission](../reference/api.md#optional-ticket-admission) and see `Scripts/ConnectionManagement.cs` in Developer Reference. Use `TryGetUserId` on the server after admission and shard transfers.

For additional examples, import [Developer Reference](../getting-started/samples.md#developer-reference) and open `Scripts/SessionExamples.cs`.
