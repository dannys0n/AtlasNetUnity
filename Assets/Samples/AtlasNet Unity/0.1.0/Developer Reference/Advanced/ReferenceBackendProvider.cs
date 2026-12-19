using AtlasNet;
using UnityEngine;

namespace AtlasNet.Samples.DeveloperReference
{
    // Assign the asset to NetworkManager > Backend Override with Editor Loopback off.
    public sealed class ReferenceBackendProvider : WorldBackendProvider
    {
        public override IWorldBackend CreateBackend(NetworkManager runtime) => new LoggedBackend(runtime);

        private sealed class LoggedBackend : NativeShardBackend
        {
            public LoggedBackend(NetworkManager runtime) : base(runtime, null) { }

            protected override void OnReplicaRemoved(AtlasNet.EntityId id)
            {
                base.OnReplicaRemoved(id);
                Debug.Log($"Removed replica {id}");
            }
        }
    }
}
