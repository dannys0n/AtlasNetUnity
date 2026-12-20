using AtlasNet;
using UnityEngine;

namespace AtlasNet.Samples.DeveloperReference
{
    public sealed class ReplicatedState : NetworkBehaviour
    {
        // Defaults to authority writes and everyone reads. [SerializeField] exposes initial tuning in the Inspector.
        [SerializeField] private NetworkVariable<int> health = new(100);
        // Delta-replicated collections matching NGO's event model.
        private readonly NetworkList<int> statusIds = new();
        private readonly NetworkDictionary<int, int> counters = new();

        public override void OnNetworkSpawn()
        {
            health.OnValueChanged += HealthChanged;
            statusIds.OnListChanged += StatusChanged;
            counters.OnDictionaryChanged += CounterChanged;
            DisplayHealth(health.Value); // Include late joiners.
            foreach (int status in statusIds) Debug.Log($"Initial status: {status}");
        }

        public void ApplyDamage(int damage)
        {
            if (!HasAuthority || damage <= 0) return;
            health.Value = Mathf.Max(0, health.Value - damage);
        }

        public void AddStatus(int statusId)
        {
            if (HasAuthority && !statusIds.Contains(statusId)) statusIds.Add(statusId);
        }

        public void SetCounter(int key, int value)
        {
            if (HasAuthority) counters[key] = value;
        }

        private void HealthChanged(int previous, int current) => DisplayHealth(current);
        private void StatusChanged(NetworkListEvent<int> change) => Debug.Log($"Status {change.Type}: {change.Value}");
        private void CounterChanged(NetworkDictionaryEvent<int, int> change) => Debug.Log($"Counter {change.Type}: {change.Key}={change.Value}");
        private void DisplayHealth(int value) => Debug.Log($"Health: {value}");

        public override void OnNetworkDespawn()
        {
            health.OnValueChanged -= HealthChanged;
            statusIds.OnListChanged -= StatusChanged;
            counters.OnDictionaryChanged -= CounterChanged;
        }
    }
}
