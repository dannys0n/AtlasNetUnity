---
title: AtlasNetTransport
description: Set native and browser endpoints and client timeouts.
---

Provides the client endpoint for [NetworkManager](./network-manager.md). Keep both components on the same GameObject.

## Connection data

| Setting | Component default | Use |
| --- | --- | --- |
| Address | `127.0.0.1` | Native ingress host |
| Port | 7777 | Shared endpoint port. The Local deployment listens on **5919** for UDP. |
| Override WebSocket Endpoint | Off | Give Web clients a separate address, port and TLS setting. |
| WebSocket address | `127.0.0.1` | Host and optional proxy path |
| WebSocket port | 5921 | Gateway port |
| Use Secure WebSockets | Off | Use `wss://` for an HTTPS page. |
| Connect Timeout (s) | 30 | Maximum wait for the first session response, including the handshake |
| Disconnect Timeout (s) | 30 | Inactivity limit. Zero disables the Unity watchdog. |

## Set separate endpoints

Before calling `StartClient()`, configure the manager and its transport. Leave **Use Browser Host Address** off to keep the explicit Web endpoint.

```csharp
manager.ConfigureConnection("game.example", 5919);
manager.NetworkTransport.SetWebSocketEndpoint("game.example/atlasnet", 443, true);
manager.StartClient();
```

Call `ClearWebSocketEndpoint()` while stopped to restore the shared endpoint. See [browser host resolution](../guides/connections.md#join-from-a-browser) for the Local and Cloud defaults.

[View AtlasNetTransport source](https://github.com/dannys0n/AtlasNetUnity/blob/main/Packages/com.atlasnet.unity/Runtime/AtlasNetTransport.cs)
