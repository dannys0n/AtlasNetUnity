using AtlasNet;
using UnityEngine;

namespace AtlasNet.Samples.DeveloperReference
{
    [DefaultExecutionOrder(100)] // Bind after NetworkManager.Awake and before automatic startup.
    public sealed class NetworkingUtilities : MonoBehaviour
    {
        NetworkManager manager;
        const string Channel = "reference.tick";

        public void InspectPeer(SessionId peer)
        {
            if (!manager || !manager.IsRunning) return;
            NetworkTime local = manager.LocalTime;
            NetworkTime server = manager.ServerTime;
            Debug.Log($"Local tick {local.Tick}, estimated server tick {server.Tick}, " +
                      $"server seconds {server.Time:F2}, rate {manager.TickRate} Hz");
            var flags = manager.GetTransportCapabilities(peer);
            Debug.Log($"Reported capabilities: {flags}");
            if (manager.TryGetPeerMetrics(peer, out var bytes, out var ping))
                Debug.Log($"{bytes} bytes sent, {ping} ms");
        }

        // Register once per session. Native shards currently require entity RPCs instead.
        void OnEnable()
        {
            manager = NetworkManager.Singleton;
            if (!manager)
            {
                Debug.LogWarning("Enable a NetworkManager before this example.", this);
                enabled = false;
                return;
            }

            if (manager.UsesEditorLoopback)
                manager.CustomMessagingManager.RegisterNamedMessageHandler(Channel, ReceiveTick);
        }

        void OnDisable()
        {
            if (manager && manager.UsesEditorLoopback)
                manager.CustomMessagingManager.UnregisterNamedMessageHandler(Channel);
        }

        public void SendLocalTick()
        {
            if (!manager || !manager.UsesEditorLoopback || !manager.IsConnectedClient) return;
            using var writer = new NetWriter();
            writer.Write(manager.LocalTime.Tick);
            manager.CustomMessagingManager.SendNamedMessage(Channel, manager.LocalSession, writer);
        }

        void ReceiveTick(SessionId sender, NetReader reader) =>
            Debug.Log($"Session {sender} sent tick {reader.ReadUInt()}");
    }
}
