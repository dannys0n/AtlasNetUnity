using AtlasNet;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace AtlasNet.Samples.ClientPrediction
{
    public sealed class PredictionInput : NetworkBehaviour
    {
        [SerializeField] Animator animator;
        [SerializeField] PredictedCharacterController motor;

        void Update()
        {
            if (!IsSpawned || !IsOwner) return;
            Vector2 move = Vector2.zero;
            bool sprint = false;
            bool jump = false;
#if ENABLE_INPUT_SYSTEM
            var keys = Keyboard.current;
            if (keys != null)
            {
                move.x = keys.dKey.ReadValue() - keys.aKey.ReadValue();
                move.y = keys.wKey.ReadValue() - keys.sKey.ReadValue();
                sprint = keys.leftShiftKey.isPressed;
                jump = keys.spaceKey.wasPressedThisFrame;
            }
#elif ENABLE_LEGACY_INPUT_MANAGER
            move = new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
            sprint = Input.GetKey(KeyCode.LeftShift);
            jump = Input.GetKeyDown(KeyCode.Space);
#endif
            move = Vector2.ClampMagnitude(move, 1f);
            if (animator) animator.SetFloat("Speed", move.magnitude);
            // The motor applies local input in the facing direction and replays it on correction.
            float yaw = move == Vector2.zero ? transform.eulerAngles.y : Mathf.Atan2(move.x, move.y) * Mathf.Rad2Deg;
            motor.SetInput(Vector2.up * move.magnitude, yaw, sprint, jump);
        }
    }
}
