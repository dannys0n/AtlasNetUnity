---
title: Install the package
description: Install AtlasNet Unity through Unity Package Manager and import its optional sample.
---

## Requirements

Use the repository's Unity **6000.7.1f1** version for the closest match to these examples. The package declares Unity `6000.0` as its minimum, but broader version compatibility needs separate testing.

Starter Kit and Client Prediction use Editor Loopback and require no external services. For a real cluster, follow [Local or Cloud deployment](../deployment/native-soccer.md). The package does not depend on NGO, FishNet, or Multiplayer Play Mode.

## Add the Git package

Open Unity's Package Manager, choose **Install package from git URL** (wording varies by Unity version), and enter:

```text
https://github.com/dannys0n/AtlasNetUnity.git?path=/Packages/com.atlasnet.unity#main
```

![Choose Install package from git URL in Unity Package Manager](../../screenshots/Intro_UPMInstall.png)

Unity imports the runtime, editor inspectors, and RPC code generator as a package. Your gameplay scripts and prefabs stay in your project's `Assets` folder; you should not copy package runtime files there.

:::tip Pin a revision for repeatable projects
Use `#main` for the current release. Unity locks Git dependencies to a commit. To pick up newer changes, update the Git package in Package Manager. Pin a commit hash if your team needs an exact revision.
:::

Unity can also install from a local `Packages/com.atlasnet.unity/package.json` checkout when you are developing the framework itself.

## Import optional samples

In Package Manager, select **AtlasNet Unity → Samples**. Import **Starter Kit** or another example. Unity copies each import into `Assets/Samples/AtlasNet Unity/<package version>/`. Keep local edits separate when upgrading. The milestone presentations and shooter assets are excluded.

Use a URP project for the playable samples. For Native Soccer, also import TMP Essential Resources. Open **NativeSoccer** and connect to an AtlasNet backend running the matching scene and prefab list.

## Input settings

Starter Kit and Client Prediction read WASD from the Input System or the legacy Horizontal and Vertical axes. Native Soccer also uses legacy input. Choose **Both** under **Project Settings → Player → Active Input Handling** for Soccer.

Continue with [your first local session](./first-session.md) or choose from the [sample scenes](./samples.md).
