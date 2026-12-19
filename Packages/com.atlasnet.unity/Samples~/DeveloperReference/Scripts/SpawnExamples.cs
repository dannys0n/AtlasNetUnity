using AtlasNet;
using UnityEngine;

namespace AtlasNet.Samples.DeveloperReference
{
    public sealed class SpawnExamples : NetworkBehaviour
    {
        [SerializeField] NetworkObject registeredPrefab;

        public NetworkObject SpawnAt(Vector3 position)
        {
            if (!HasAuthority) return null;
            return NetworkManager.Spawn(registeredPrefab, position, Quaternion.identity);
        }

        public void SetVisibleTo(SessionId viewer, bool visible)
        {
            if (!HasAuthority) return;
            if (visible) NetworkObject.NetworkShow(viewer);
            else NetworkObject.NetworkHide(viewer);
        }

        public void Remove()
        {
            if (HasAuthority) NetworkObject.Despawn();
        }
    }
}
