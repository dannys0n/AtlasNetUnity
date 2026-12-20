# NativeSoccer

Open Scenes/NativeSoccer in a URP project with TMP Essential Resources. Deploy the same scene on the Linux shard. Use the ingress address to join from Windows or open the deployed browser link. Editor Loopback is disabled.

NativeSoccerPlayer inherits its rig from Character/Prefabs/AnimatorPlayer. The child Robot.fbx contains the mesh and clips. The server writes Speed and sends Wave using NetworkAnimator. SampleWaveLayer blends the gesture over locomotion.
