---
title: Deploy Native Soccer
description: Build and deploy Linux Unity shards and optional Web or Windows clients with the Development Deployment window.
---

Choose **Local** for a cluster on your machine or **Cloud** to deploy to AWS. Both targets use the same build profiles. For a single player in Play Mode, [run Starter Kit](../getting-started/first-session.md) instead.

## Prerequisites

- Install AtlasNet Unity in a URP project, import **Native Soccer** from Package Manager, and import TMP Essential Resources.
- Install Linux Dedicated Server build support. Add Web or Windows build support for the clients you want to build.
- Install Docker with Linux containers. For local testing use Docker Compose 2.17 or newer with BuildKit.
- Obtain a compatible AtlasNet Linux x64 runtime for the Unity shard module. The package supplies Docker recipes, and Terraform templates.

## Build profiles for either target

Local and Cloud share the same Unity profiles and output paths. Use **Open Build Profiles** to manage scenes and platform settings. In Unity 6.7, **Create** makes a missing profile with Unity defaults. Earlier versions can create it in Unity's Build Profiles window. Assign a Linux x64 Dedicated Server profile and any required Web or Windows x64 client profiles. Use **Edit** to open a selected profile.

The tool remembers your selections and detects a unique match or an active compatible profile. When several match, choose the intended variant explicitly. Check the global scene list or each profile's override before building. For this sample use NativeSoccer as the startup scene. Other games can use their own scenes without importing the sample.

Keep the deployment window open during platform switches. The build resumes after compilation. Rebuild older outputs once for the new Linux executable `linux/AtlasNetServer.x86_64` and Windows executable `AtlasNetClient.exe`. Web output stays in `web/`.

### Client startup

**Connect Editor** uses one active NetworkManager in the open scene. It overrides Editor Loopback for that run and connects to local UDP port 5919. Ordinary Play Mode keeps the configured settings.

For automatic browser entry, set **Auto Connect on Startup** to **Browser Only** and enable **Use Browser Host Address**. HTTP uses the page host on port 5921. HTTPS uses the same host and port with the `/atlasnet` proxy route. Append `?join=manual` for the Soccer role menu. For a custom login flow leave startup on **Manual** and call `StartClient()` when ready.

## Local cluster

Open **Tools → AtlasNet → Development Deployment → Local**. This runs one Linux x64 AtlasNet node on your machine with multiple Unity shard processes. Use an AVX2-capable host and a local Docker context. AWS and Terraform are unnecessary.

1. Click **Validate Docker**. Choose the folder containing AtlasNetNode, AtlasNetShardWorker, AtlasNetSteamNetSock.so, AtlasNetUnityShard.so and libAtlasNetModule.so from the same backend build. The folder may be outside the project.
2. Click **Build server**. For browser testing, also click **Build Web client** and enable **Serve Web client**.
3. Choose the desired shard count and 2D partition heuristic. Click **Start / Restart**. Each restart disconnects clients and resets the temporary world. The controller can allocate fewer regions when the pitch is empty.
4. Open the NativeSoccer scene and click **Connect Editor** to enter Play Mode as a player. To spectate, enter Play Mode normally and choose **Remote Manager**. Additional local clients can connect to UDP port 5919. **Open browser** launches [the local Web client](http://127.0.0.1:8094/) using WebSocket port 5921. By default only this machine can connect.
5. **Status** checks an existing stack after a domain reload. **Live logs** follows the containers in the output panel. **Stop** removes this project's containers, network and temporary volumes. Closing Unity alone leaves Docker running.

### Test on a trusted LAN (Windows)

Enable **Expose to LAN**, choose the Wi-Fi or Ethernet address, then click **Start / Restart**. Review the address and subnet before approving the Windows administrator prompt. The tool opens inbound Windows Firewall rules for that address and adapter on all profiles, limited to the displayed subnet. Native clients use UDP 5919 and WebSocket clients use TCP 5921. **Serve Web client** also opens HTTP 8094 and displays a QR code. Use **Copy UDP address** for native clients.

Closing Unity leaves the stack and rules active. Click **Stop** or restart with LAN disabled and approve the cleanup prompt. If the network changes, refresh the adapter list and restart.

The generated Compose files are in `Library/AtlasNetLocal`. Stop the stack before deleting Library or moving the project. Only one stack can bind these ports at a time.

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
