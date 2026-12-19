# AtlasNet Unity

An experimental Unity networking framework for shared worlds that span multiple simulation workers. Build with familiar GameObjects, prefabs, RPCs, and replicated variables. AtlasNet Unity demonstrates spatial interest and authority handoffs, with native UDP and browser WebSocket clients sharing one world.

The package connects to the AtlasNet C++ backend. Editor Loopback provides a single in-process host for local development. Client prediction is available for testing and its API is provisional.

## Quick start

In Unity Package Manager, choose **Install package from Git URL** and paste:

```text
https://github.com/dannys0n/AtlasNetUnity.git?path=/Packages/com.atlasnet.unity#main
```

For an Inspector tour and copyable code snippets, import **Developer Reference**.

In Package Manager, open **AtlasNet Unity → Samples**. Import **Starter Kit**. Open **StarterKit** under `Assets/Samples/AtlasNet Unity/` and press Play. To connect to a deployed AtlasNet world, turn off **Editor Loopback** on the NetworkManager and use a scene with the same registered prefabs as the shard.

[Documentation](https://dannys0n.github.io/AtlasNetUnity/) Â· [M3 presentation](https://dannys0n.github.io/AtlasNetUnity/m3/)
