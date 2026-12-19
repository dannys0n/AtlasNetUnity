using AtlasNet;
using UnityEngine;

namespace AtlasNet.Samples.DeveloperReference
{
    public sealed class ReplicatedState : NetworkBehaviour
    {
        // Defaults to authority writes and everyone reads.
        private NetworkVariable<int> health = new(100);

        public override void OnNetworkSpawn()
        {
            health.OnValueChanged += HealthChanged;
            DisplayHealth(health.Value); // Include late joiners.
        }

        public void ApplyDamage(int damage)
        {
            if (!HasAuthority || damage <= 0) return;
            health.Value = Mathf.Max(0, health.Value - damage);
        }

        private void HealthChanged(int previous, int current) => DisplayHealth(current);
        private void DisplayHealth(int value) => Debug.Log($"Health: {value}");

        public override void OnNetworkDespawn() => health.OnValueChanged -= HealthChanged;
    }
}
