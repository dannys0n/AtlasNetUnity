# ClientPrediction

Open Scenes/ClientPrediction in a URP project. Press Play and move with WASD. The manager starts one Editor Loopback player automatically. No separate server is required.

PredictionInput passes movement and heading to PredictedCharacterController. The motor owns simulation and replay. Editor Loopback shows local input. Test corrections against a deployed shard with matching prefabs.

The player prefab contains a nested Robot.fbx with a skinned mesh and embedded clips. The controller uses only Idle and Walk. The owner sets Speed on the child Animator. NetworkAnimator replicates it to other players. Keep Apply Root Motion off so the movement component controls the root.
