---
slug: /
sidebar_label: Overview
title: AtlasNet Unity
description: Unity networking for a world simulated by multiple servers.
---

AtlasNet Unity connects Unity clients to a shared world. Each server process, or **shard**, simulates part of the world. An object can move between shards while keeping its network identity.

## Get started

1. [Install the package](./getting-started/installation.md) from Git.
2. [Run Starter Kit](./getting-started/first-session.md) in Play Mode.
3. [Network your own prefab](./guides/prefabs-components.md).

## Choose a test environment

| Environment | Use it for | Requirements |
| --- | --- | --- |
| [Editor Loopback](./getting-started/first-session.md) | One player, input and spawn callbacks | Unity Editor |
| [Local](./deployment/native-soccer.md#local-cluster) | Multiple clients and shard handoffs | Docker Compose and Linux runtime |
| [Cloud](./deployment/native-soccer.md#cloud-deployment) | Players on different networks | AWS EKS and Terraform |

## Reference

- [Components](./reference/api.md#built-in-components) — Inspector fields and defaults
- [Gameplay API](./reference/api.md) — properties, methods and callbacks
- [Backend support](./reference/backends.md) — what works in each environment
- [Troubleshooting](./troubleshooting.md) — symptoms and fixes

**Version 0.7.0** · Tested project **Unity 6000.7.1f1** · [Experimental features and limits](./troubleshooting.md#what-this-prototype-does-not-promise)

[Samples](./getting-started/samples.md) · [Shooter recording](https://youtu.be/4-gM8oYjoGM) · [M2](https://dannys0n.github.io/AtlasNetUnity/m2/) · [M3](https://dannys0n.github.io/AtlasNetUnity/m3/)
