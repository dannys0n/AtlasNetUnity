# StarterKit

Open Scenes/StarterKit in a URP project. Press Play and move with WASD. The manager starts one Editor Loopback player automatically. No separate server is required.

OwnerMovement reads input only on the owning player. NetworkTransform publishes owner-written position and rotation. Change speed on the player prefab to experiment.

The player prefab contains a nested Robot.fbx with a skinned mesh and embedded clips. The controller uses only Idle and Walk. The owner sets Speed on the child Animator. NetworkAnimator replicates it to other players. Keep Apply Root Motion off so the movement component controls the root.
