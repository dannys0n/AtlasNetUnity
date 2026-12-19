using UnityEngine;

namespace AtlasNet
{
    [DisallowMultipleComponent, RequireComponent(typeof(NetworkManager))]
    [AddComponentMenu("AtlasNet/Network Diagnostics")]
    public sealed class NetworkDiagnostics : MonoBehaviour
    {
        public float ReceivedKiBPerSecond { get; private set; }
        public float SentKiBPerSecond { get; private set; }
        public float RoundTripMilliseconds { get; private set; } = -1;
        public int Replicas => manager ? manager.SpawnedCount : 0;
        private NetworkManager manager;
        private double previous;
        private long previousReceived, previousSent;

        private void OnEnable()
        {
            manager = GetComponent<NetworkManager>();
            previous = Time.realtimeSinceStartupAsDouble;
            previousReceived = manager.ClientBytesReceived;
            previousSent = manager.BytesSent;
        }

        private void Update()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            double duration = now - previous;
            if (duration < 1) return;
            long received = manager.ClientBytesReceived, sent = manager.BytesSent;
            ReceivedKiBPerSecond = Mathf.Max(0, (float)((received - previousReceived) / duration / 1024));
            SentKiBPerSecond = Mathf.Max(0, (float)((sent - previousSent) / duration / 1024));
            RoundTripMilliseconds = manager.IsConnectedClient && manager.TryGetPeerMetrics(default, out _, out float ping) ? ping : -1;
            previousReceived = received;
            previousSent = sent;
            previous = now;
        }
    }
}
