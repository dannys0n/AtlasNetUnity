using AtlasNet;
using UnityEngine;

namespace AtlasNet.Samples.DeveloperReference
{
    // Assign callbacks before the manager starts. Use one approval handler per manager.
    [DefaultExecutionOrder(100)] // Bind after NetworkManager.Awake and before automatic startup.
    public sealed class ConnectionManagement : MonoBehaviour
    {
        NetworkManager manager;
        [SerializeField] bool acceptingPlayers = true;
        [SerializeField] bool requireTicket;

        // For UnityTicket listeners only. Obtain a fresh ticket from a trusted sign-in service.
        public void JoinWithTicket(byte[] ticket)
        {
            if (!manager || manager.IsRunning) return;
            if (ticket == null || ticket.Length != 32) throw new System.ArgumentException("Expected 32 ticket bytes.");
            manager.ConnectionData = (byte[])ticket.Clone();
            manager.StartClient();
        }

        void OnEnable()
        {
            manager = NetworkManager.Singleton;
            if (!manager)
            {
                Debug.LogWarning("Enable a NetworkManager before this example.", this);
                enabled = false;
                return;
            }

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
            // The deciding shard receives the issuer's user ID. It never receives the bearer ticket.
            if (requireTicket && string.IsNullOrEmpty(request.TicketUserId))
            {
                response.Reason = "Sign in before joining.";
                return;
            }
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

        // Call on the shard simulating the connection. Resolve again after a handoff.
        // Pass the actor's OwnerSession or the sender supplied by AtlasNet, never a client argument.
        public bool TryGetAccountId(SessionId session, out string userId)
        {
            userId = string.Empty;
            return manager && manager.TryGetUserId(session, out userId);
        }

        void Connected(SessionId id) => Debug.Log($"Connected: {id}");
        void Disconnected(SessionId id) => Debug.Log($"Disconnected: {id}, {manager.DisconnectReason}");
        void Failed() => Debug.LogWarning(manager.LastTransportError);
    }
}
