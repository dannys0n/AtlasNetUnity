using AtlasNet;
using UnityEngine;

namespace AtlasNet.Samples.DeveloperReference
{
    // Assign callbacks before the manager starts. This example owns the two delegate slots.
    public sealed class ConnectionManagement : MonoBehaviour
    {
        [SerializeField] NetworkManager manager;
        [SerializeField] bool acceptingPlayers = true;

        void OnEnable()
        {
            manager.ConnectionApproval = Approve;
            manager.PlayerSpawnPosition = ChooseSpawn;
            manager.OnClientConnectedCallback += Connected;
            manager.OnClientDisconnectCallback += Disconnected;
            manager.OnTransportFailure += Failed;
        }

        void OnDisable()
        {
            if (!manager) return;
            if (manager.ConnectionApproval == Approve) manager.ConnectionApproval = null;
            if (manager.PlayerSpawnPosition == ChooseSpawn) manager.PlayerSpawnPosition = null;
            manager.OnClientConnectedCallback -= Connected;
            manager.OnClientDisconnectCallback -= Disconnected;
            manager.OnTransportFailure -= Failed;
        }

        // A maintenance gate, not proof of identity. Treat connection data as untrusted.
        bool Approve(SessionId session, byte[] data) => acceptingPlayers;

        // Two demonstration spawn points. Check occupancy in a real game.
        Vector3 ChooseSpawn(SessionId session) =>
            new Vector3(session.Value % 2 == 0 ? -3f : 3f, 0f, 0f);

        void Connected(SessionId id) => Debug.Log($"Connected: {id}");
        void Disconnected(SessionId id) => Debug.Log($"Disconnected: {id}, {manager.DisconnectReason}");
        void Failed() => Debug.LogWarning(manager.LastTransportError);
    }
}
