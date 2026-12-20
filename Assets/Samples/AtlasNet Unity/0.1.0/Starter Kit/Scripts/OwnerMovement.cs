using AtlasNet;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace AtlasNet.Samples.StarterKit
{
    public sealed class OwnerMovement : NetworkBehaviour
    {
        [SerializeField] Animator animator;
        [SerializeField] CharacterController motor;
        [SerializeField] float speed = 5f;

        void Update()
        {
            if (!IsSpawned || !IsOwner) return;
            Vector2 move = Vector2.zero;
#if ENABLE_INPUT_SYSTEM
            var keys = Keyboard.current;
            if (keys != null)
            {
                move.x = keys.dKey.ReadValue() - keys.aKey.ReadValue();
                move.y = keys.wKey.ReadValue() - keys.sKey.ReadValue();
            }
#elif ENABLE_LEGACY_INPUT_MANAGER
            move = new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
#endif
            move = Vector2.ClampMagnitude(move, 1f);
            animator.SetFloat("Speed", move.magnitude);
            var direction = new Vector3(move.x, 0f, move.y);
            if (direction != Vector3.zero)
                transform.rotation = Quaternion.LookRotation(direction);
            motor.SimpleMove(direction * speed);
        }
    }
}
