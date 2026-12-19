using AtlasNet;
using UnityEngine;

namespace AtlasNet.Samples.DeveloperReference
{
    public sealed class HandoffState : NetworkBehaviour
    {
        private int cooldownTicks;

        public override void OnNetworkTick()
        {
            if (HasAuthority && cooldownTicks > 0) cooldownTicks--;
        }

        public bool TryActivate()
        {
            if (!HasAuthority || cooldownTicks > 0) return false;
            cooldownTicks = 30;
            return true;
        }

        // Carry simulation-only data to the next worker. Keep the field order identical.
        protected override void WriteHandoffState(NetWriter writer) => writer.Write(cooldownTicks);
        protected override void ReadHandoffState(NetReader reader) => cooldownTicks = reader.ReadInt();
    }
}
