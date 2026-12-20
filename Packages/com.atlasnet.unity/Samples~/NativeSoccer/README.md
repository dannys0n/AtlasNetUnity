# Native Soccer

Two teams share one pitch and one ball. Each player sends movement input to the shard simulating their character. That shard moves the Rigidbody and replicates the result. The browser and Windows players join the same world.

## Play

1. Import Native Soccer into a URP project. Import TMP Essential Resources and choose **Both** for Active Input Handling in Player settings.
2. Open **Scenes/NativeSoccer.unity**. Use this same scene and its prefab registry in the Linux Dedicated Server and client builds. This sample needs a running AtlasNet deployment. For offline play, use Starter Kit.
3. Start the Linux shards with the Unity integration. For local Compose, stage the server as **NativeSoccer.x86_64** using the integration’s **compose/stage-runtime.sh**. All shards in a match need the same fresh shared file path in ATLASNET_SOCCER_MATCH_CLAIM so only one shard spawns the ball.
4. Enter Play Mode and select **Join AtlasNet**. For local Compose use **127.0.0.1** and UDP port **5919**. Alternatively serve the Web build over HTTP on the gateway host. Browsers automatically join on WebSocket port **5921**. HTTPS deployments proxy WebSocket traffic through **/atlasnet**.

Move with WASD, arrow keys or the stick. Run into the ball to kick it toward the indicated goal. Press Space or tap Wave Button to wave. Open another client to watch movement and scoring replicate.

## Follow one play

| Open | What to look for |
| --- | --- |
| Scripts/NativeSoccerLauncher.cs | Starts the configured backend and selects player, spectator or dedicated server. |
| Gameplay/Scripts/SoccerSession.cs | Spawns the match ball once and follows the local player. |
| Prefabs/NativeSoccerPlayer.prefab | NetworkObject, server-written NetworkTransform and NetworkAnimator on the robot rig. |
| Gameplay/Scripts/SoccerPlayer.cs | SetMoveRpc sends input. FixedUpdate moves the authoritative body. Handoff state preserves recent input when authority moves. |
| Gameplay/Scripts/SoccerBall.cs | ContactFrom routes a kick to the ball’s authority. Only that shard applies the impulse. |
| Gameplay/Scripts/SoccerMatch.cs | Replicated scores persist for late joiners. The goal sequence triggers celebrations. |
| Prefabs/SoccerHud.prefab | Edit the score, clock, movement stick and wave button directly in Unity. |

## Optional diagnostics

Select **Remote Manager** instead of joining as a player to follow the ball or players, filter shard regions and display a join QR code. Configure its join URL on the launcher. Turn off **Enable Load Clients** to hide Windows load controls. The spectator and stress test code lives in **Diagnostics**. The **Metrics** panel shows network statistics with Tab.

## Integration details

Normal kicks use the framework’s authority RPC. If the player’s shard has no ball replica, **Integration/NativeSoccerBackend.cs** accepts a nearby ball ID as a hint. The player shard supplies its own position and movement, and the ball shard checks reach before applying contact. The adapter also provides team metadata and handles test client input. Ordinary movement and scoring do not require custom packets.
