using UnityEngine;

namespace AtlasNet
{
    // Multi-worker simulation for repository tests only. Excluded from UPM.
    public sealed class LegacyDemoBackendProvider : WorldBackendProvider
    {
        public override IWorldBackend CreateBackend(NetworkManager manager) => new LocalWorldBackend(manager);
    }
}
