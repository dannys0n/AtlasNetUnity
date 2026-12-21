---
title: Deploy Native Soccer
description: Build and deploy Linux Unity shards and optional Web or Windows clients with the Development Deployment window.
---

Open **Tools → AtlasNet → Development Deployment**. Choose **Local** to run Docker Compose or **Cloud** to deploy to AWS. For single-player testing, [run Starter Kit](../getting-started/first-session.md) instead.

## Prerequisites

- Import **Native Soccer** in a URP project and install TMP Essential Resources.
- Install Linux Dedicated Server support and the client modules you need.
- Start Docker with Linux containers. Local requires Compose 2.17+, BuildKit and an AVX2-capable host.
- Supply a matching Linux x64 AtlasNet runtime. The Unity package includes deployment recipes, not the backend binaries.

## Build profiles for either target

1. Validate Docker on **Local** or AWS on **Cloud**.
2. Select a Linux x64 Dedicated Server profile and a Web or Windows x64 client profile.
3. Click **Edit** to verify that NativeSoccer is the first enabled scene for each build. Use the same prefab registry across builds.

Use **Create** for a missing profile in Unity 6.7. On earlier versions use **Open Build Profiles**. Keep the window open during platform switches.

| Build action | Output |
| --- | --- |
| Build server | `linux/AtlasNetServer.x86_64` |
| Build Web client | `web/index.html` |
| Build Windows client | `AtlasNetClient.exe` in the Windows output folder |

### Client startup

Native Soccer uses **Browser Only** and **Use Browser Host Address**. Add `?join=manual` to open the role menu. See [client connections](../guides/connections.md) for custom games.

## Local cluster

1. Click **Validate Docker**. Under **Linux AtlasNet binaries**, select the folder containing `AtlasNetNode`, `AtlasNetShardWorker`, `AtlasNetSteamNetSock.so`, `AtlasNetUnityShard.so` and `libAtlasNetModule.so`.
2. Click **Build server**. For browsers, also click **Build Web client** and enable **Serve Web client**.
3. Select the shard count and partition heuristic. Click **Start / Restart**. This disconnects players and resets the temporary world.

| Control | Result |
| --- | --- |
| Connect Editor | Enter Play Mode with the active NetworkManager on local UDP 5919. |
| Open browser | Load the Web client on HTTP 8094. |
| Copy UDP address | Copy the native client host and port. |
| Copy Web link | Copy the browser URL. |
| Status | Check the existing cluster after an Editor reload. |
| Live logs | Follow container output. |
| Stop | Remove project containers, network, temporary volumes and managed LAN rules. |

To spectate, enter Play Mode normally and select **Remote Manager**. An empty pitch may have fewer active regions than the configured shard count.

### Test on a trusted LAN (Windows)

1. Enable **Expose to LAN** and select Wi-Fi or Ethernet.
2. Check the IP address and subnet. Click **Start / Restart** and approve the Windows prompt.
3. Scan the QR code from the same network with **Serve Web client** enabled.

Windows Firewall allows the selected subnet on that adapter and address across all profiles. The rules cover UDP 5919, TCP 5921 and, when serving Web, TCP 8094.

**Closing Unity leaves Docker and LAN rules active.** Click **Stop** before deleting `Library/AtlasNetLocal` or moving the project. To continue locally, disable LAN and restart.

### Optional runtime image

**Runtime image** overrides the binaries folder. Supply your own compatible Linux amd64 image with the AtlasNet binaries and modules in `/opt/atlasnet`, library paths configured and AtlasNetNode as its entrypoint. The tool adds the Unity build and node configuration. No private registry or image is assumed.

## Cloud deployment

Open **Tools → AtlasNet → Development Deployment → Cloud**. Install AWS CLI, Terraform and kubectl, then sign in with your AWS profile.

1. Select your AWS CLI profile and **Validate AWS**.
2. Check the server profile and output path, then click **Build server**. Use **Build Web client** for browser players and optionally **Build Windows client** for native testing.
3. Under **Containerize your server**, validate Docker, point **Linux AtlasNet binaries** at the runtime directory, and run **Validate AtlasNet Runtime**. Click **Containerize with Docker**.
4. Run **Validate Terraform**. The tool seeds missing templates into the project's `.atlasnet-deployment/terraform` directory and keeps existing configuration and state.
5. Under **Start/Update EKS Cluster**, use **Use my public IP** or provide the administrator IPv4 CIDR. Review and confirm the cluster plan. The CIDR is for access to the EKS control plane. Players use the game's ingress.
6. Under **Upload and Deploy to EKS**, publish the browser endpoint if serving Web builds. Review and confirm the CloudFront plan, then use **Upload and deploy build**. Use **Refresh status** and check the output log for deployment results.

Use the same Soccer scene and prefab registry across clients and shards. Disable Editor Loopback when connecting from the Editor. Player builds ignore this setting.

### Check the AWS deployment

In **Amazon EKS → Clusters**, select the cluster created by the deployment. Check its status and node count, then use **Refresh status** in Unity to check the game workloads. The screenshot shows an example with four nodes. The number of active shards can differ from the node count.

![AtlasNet Soccer cluster and worker count in Amazon EKS](<../../screenshots/AtlasNet EKS - redacted.png>)

For browser access, check that the distribution is enabled in **CloudFront → Distributions**. Use the published HTTPS link from Unity for players.

![Enabled browser distribution in CloudFront](<../../screenshots/AtlasNet CloudFront - redacted.png>)

## Join and verify

- **Web.** Open the published HTTPS join link, or scan the QR code in the deployment window. Use the Web endpoint supplied by the deployment.
- **Windows or Editor.** Copy the native address from the deployment window. Open the matching client or scene, enter the native ingress address and port, and join as a player or Remote Manager.
- **Smoke test.** Join with two separately connected players, move both, and check that each receives the other's state when in interest. Open Remote Manager to inspect regions on a multi-shard deployment.

## Stop the deployment

Click **Teardown EKS**, review the shutdown plan, and confirm it. The tool retains the image registry, claims volume, and CloudFront hostname for reuse. Check retained resources in AWS when estimating ongoing costs.
