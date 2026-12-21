---
slug: /
title: AtlasNet Unity
description: Install AtlasNet Unity, build networked gameplay, and deploy a shared world with AtlasNet shards.
sidebar_label: Overview
---

AtlasNet Unity is an experimental networking package for Unity. Players connect to one shared world. Server processes called **shards** each simulate part of that world. When a player crosses a boundary, another shard can take over the character while the player stays connected.

## Start here

1. [Install AtlasNet Unity](./getting-started/installation.md) through Unity Package Manager.
2. [Run Starter Kit](./getting-started/first-session.md) to move a player in the Editor without a server.
3. [Configure client connections](./guides/connections.md) when you are ready to join a running world.

## Choose a test environment

| What you want to check | Where to run it | What you need |
| --- | --- | --- |
| Input, spawning and gameplay callbacks | [Editor Loopback](./getting-started/first-session.md) | One Unity Editor |
| Two devices, real networking and shard handoffs | [Local cluster](./deployment/native-soccer.md#local-cluster) | Docker Compose, Linux runtime and server build |
| Players on different networks | [Cloud deployment](./deployment/native-soccer.md#cloud-deployment) | AWS, Terraform and the deployment tools |

## Build gameplay

| Task | Guide |
| --- | --- |
| Set up a player | [Register prefabs](./guides/prefabs-components.md) and [spawn objects](./guides/spawning.md) |
| Decide who controls an object | [Ownership and authority](./concepts/authority.md) |
| Sync a health value or request an action | [Network variables](./guides/network-variables.md) and [RPCs](./guides/rpcs.md) |
| Move and animate characters | [Movement](./guides/movement.md), [prediction](./guides/prediction.md) and [physics and animation](./guides/physics-animation.md) |
| Understand a change of shard | [Interest, ghosts and handoffs](./guides/interest-handoffs.md) |

## Package and compatibility

The Git package on `main` is version **0.7.0**. The repository project uses Unity **6000.7.1f1**. The package declares Unity **6000.0** as its minimum.

See the [API reference](./reference/api.md), [backend compatibility](./reference/backends.md) and [known limitations](./troubleshooting.md#what-this-prototype-does-not-promise). Client prediction and contact delegation are experimental.

## Demonstrations

[Native Soccer](./getting-started/samples.md) is the included multiplayer game. The separate [shooter recording](https://youtu.be/4-gM8oYjoGM) shows two clients and two worker views. The [M2](https://dannys0n.github.io/AtlasNetUnity/m2/) and [M3](https://dannys0n.github.io/AtlasNetUnity/m3/) presentations document earlier versions.
