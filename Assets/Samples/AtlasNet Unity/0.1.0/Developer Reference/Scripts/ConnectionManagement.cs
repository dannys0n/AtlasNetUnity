using AtlasNet;
using UnityEngine;

namespace AtlasNet.Samples.DeveloperReference
{
    // Assign callbacks before the manager starts. Use one approval handler per manager.
    public sealed class ConnectionManagement : MonoBehaviour
    {
        [SerializeField] NetworkManager manager;
        [SerializeField] bool acceptingPlayers = true;

        void OnEnable()
        {
            manager.ConnectionApprovalCallback = Approve;
            manager.OnConnectionRejected += Rejected;
            manager.OnClientConnectedCallback += Connected;
            manager.OnClientDisconnectCallback += Disconnected;
            manager.OnTransportFailure += Failed;
        }

        void OnDisable()
        {
            if (!manager) return;
            if (manager.ConnectionApprovalCallback == Approve) manager.ConnectionApprovalCallback = null;
            manager.OnConnectionRejected -= Rejected;
            manager.OnClientConnectedCallback -= Connected;
            manager.OnClientDisconnectCallback -= Disconnected;
            manager.OnTransportFailure -= Failed;
        }

        // A maintenance gate, not proof of identity. Treat connection data as untrusted.
        void Approve(NetworkManager.ConnectionApprovalRequest request,
            NetworkManager.ConnectionApprovalResponse response)
        {
            if (!acceptingPlayers)
            {
                response.Reason = "The world is closed for maintenance.";
                return; // Approved defaults to false.
            }

            response.Approved = true;
            if (request.IsSpectator) return; // Keep the native observer placement.
            response.CreatePlayerObject = true;
            response.Position = ChooseSpawn(request.ClientNetworkId);
            response.Rotation = Quaternion.identity;
        }

        // Runs on the deciding server. Native clients only receive the transport error.
        void Rejected(SessionId id, string reason) => Debug.LogWarning($"Rejected {id}: {reason}");

        // Two demonstration spawn points. Check occupancy in a real game.
        Vector3 ChooseSpawn(SessionId session) =>
            new Vector3(session.Value % 2 == 0 ? -3f : 3f, 0f, 0f);

        void Connected(SessionId id) => Debug.Log($"Connected: {id}");
        void Disconnected(SessionId id) => Debug.Log($"Disconnected: {id}, {manager.DisconnectReason}");
        void Failed() => Debug.LogWarning(manager.LastTransportError);
    }
}
