---
title: Deploy Native Soccer
description: Build and deploy Linux Unity shards and optional Web or Windows clients with the Development Deployment window.
---

## Prerequisites

- Install AtlasNet Unity in a URP project, import **00 Shared** and **Native Soccer** from Package Manager, and import TMP Essential Resources.
- Install Linux Dedicated Server build support. Add Web or Windows build support for the clients you want to build.
- Install AWS CLI, Terraform, kubectl, and Docker with Linux containers available. Sign in with your AWS profile.
- Obtain a compatible AtlasNet Linux x64 runtime for the Unity shard module. The package supplies build profiles, Docker recipes, and Terraform templates.

## Build and deploy

Open **Tools → AtlasNet → Development Deployment**.

1. Select your AWS CLI profile and **Validate AWS**.
2. Check the server profile and output path, then click **Build server**. Use **Build Web client** for browser players and optionally **Build Windows client** for native testing. If Unity switches to the Web profile, wait for the switch and click **Build Web client** again.
3. Under **Containerize your server**, validate Docker, point **Linux AtlasNet binaries** at the runtime directory, and run **Validate AtlasNet Runtime**. Click **Containerize with Docker**.
4. Run **Validate Terraform**. The tool seeds missing templates into the project's `.atlasnet-deployment/terraform` directory and keeps existing configuration and state.
5. Under **Start/Update EKS Cluster**, use **Use my public IP** or provide the administrator IPv4 CIDR. Review and confirm the cluster plan. The CIDR is for access to the EKS control plane. Players use the game's ingress.
6. Under **Upload and Deploy to EKS**, publish the browser endpoint if serving Web builds. Review and confirm the CloudFront plan, then use **Upload and deploy build**. Use **Refresh status** and check the output log for deployment results.

Use the same Soccer scene and prefab registry across clients and shards. Disable Editor Loopback when connecting from the Editor. Player builds ignore this setting.

## Join and verify

- **Web.** Open the published HTTPS join link, or scan the QR code in the deployment window. Use the Web endpoint supplied by the deployment.
- **Windows or Editor.** Copy the native address from the deployment window. Open the matching client or scene, enter the native ingress address and port, and join as a player or Remote Manager.
- **Smoke test.** Join with two separately connected players, move both, and check that each receives the other's state when in interest. Open Remote Manager to inspect regions on a multi-shard deployment.

## Stop the deployment

Click **Teardown EKS**, review the shutdown plan, and confirm it. The tool retains the image registry, claims volume, and CloudFront hostname for reuse. Check retained resources in AWS when estimating ongoing costs.
