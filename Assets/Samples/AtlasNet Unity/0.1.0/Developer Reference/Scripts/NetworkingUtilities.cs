using System.Threading.Tasks;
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

        // Register once per session. Supported on Editor Loopback and native shards (capped per backend).
        void OnEnable()
        {
            manager = NetworkManager.Singleton;
            if (!manager)
            {
                Debug.LogWarning("Enable a NetworkManager before this example.", this);
                enabled = false;
                return;
            }

            if (manager.SupportsNamedMessages)
                manager.CustomMessagingManager.RegisterNamedMessageHandler(Channel, ReceiveTick);
        }

        void OnDisable()
        {
            if (manager)
                manager.CustomMessagingManager.UnregisterNamedMessageHandler(Channel);
        }

        public void SendLocalTick()
        {
            if (!manager || !manager.IsRunning || !manager.SupportsNamedMessages || !manager.IsConnectedClient) return;
            SessionId target = manager.IsHost ? manager.LocalSession : NetworkManager.ServerSessionId;
            using var writer = new NetWriter();
            writer.Write(manager.LocalTime.Tick);
            manager.CustomMessagingManager.SendNamedMessage(Channel, target, writer);
        }

        void ReceiveTick(SessionId sender, NetReader reader) =>
            Debug.Log($"Session {sender} sent tick {reader.ReadUInt()}");

        // Non-spatial global state (Valkey StateStore on native shards, in-memory in Editor Loopback).
        public async Task SaveWorldStateAsync(string key, string value)
        {
            if (!manager || !manager.IsServer) return;
            // Cancelling a wait cannot undo a write already accepted by AtlasNet.
            var write = await manager.WorldState.SetStringAsync(key, value, cancellationToken: destroyCancellationToken);
            if (!write.Succeeded) Debug.LogWarning($"WorldState write failed: {write.Error}");
        }

        public async Task<string> LoadWorldStateAsync(string key)
        {
            if (!manager || !manager.IsServer) return null;
            return await manager.WorldState.GetStringAsync(key, destroyCancellationToken);
        }
    }
}
