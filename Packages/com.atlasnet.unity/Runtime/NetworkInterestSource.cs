using UnityEngine;

namespace AtlasNet
{
    /// <summary>Configure native replica interest on the registered player prefab root.</summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("AtlasNet/Network Interest Source")]
    public sealed class NetworkInterestSource : MonoBehaviour
    {
        [SerializeField, Min(0.01f), Tooltip("Native player prefab only. Enter distance in world units, read when the shard starts.")] private float radius = 8f;
        [SerializeField, Min(0f), Tooltip("Extra distance before an existing ghost is removed.")]
        private float exitPadding = 1f;

        public float Radius => Mathf.Max(0.01f, radius);
        public float ExitPadding => Mathf.Max(0f, exitPadding);
    }
}
