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
        Vector3 lastPosition;

        public override void OnNetworkSpawn() => lastPosition = transform.position;

        void Update()
        {
            if (!IsSpawned || !IsOwner) return;
            Vector2 move = Vector2.zero;
#if ENABLE_INPUT_SYSTEM
            var keys = Keyboard.current;
            if (keys == null) return;
            move.x = keys.dKey.ReadValue() - keys.aKey.ReadValue();
            move.y = keys.wKey.ReadValue() - keys.sKey.ReadValue();
#elif ENABLE_LEGACY_INPUT_MANAGER
            move = new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
#endif
            move = Vector2.ClampMagnitude(move, 1f);
            var direction = new Vector3(move.x, 0f, move.y);
            if (direction != Vector3.zero)
                transform.rotation = Quaternion.LookRotation(direction);
            motor.SimpleMove(direction * speed);
        }

        void LateUpdate()
        {
            if (!IsSpawned) return;
            Vector3 delta = transform.position - lastPosition;
            delta.y = 0f;
            animator.SetFloat("Speed", delta.sqrMagnitude > 0.000001f ? 1f : 0f, 0.1f, Time.deltaTime);
            lastPosition = transform.position;
        }
    }
}
