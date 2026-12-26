using System;
using System.ComponentModel;
using System.Collections.Generic;
using UnityEngine;

namespace AtlasNet
{
    public sealed partial class NetworkManager
    {
        // Index only verified connection actors, never arbitrary objects owned by a session.
        private readonly Dictionary<SessionId, NetworkObject> authenticatedActors = new();

        internal void RegisterIdentity(NetworkObject actor) =>
            authenticatedActors.Add(actor.AdmissionSession, actor);

        internal void ForgetIdentity(NetworkObject actor)
        {
            if (authenticatedActors.TryGetValue(actor.AdmissionSession, out var current) && current == actor)
                authenticatedActors.Remove(actor.AdmissionSession);
        }

        /// <summary>Gets the verified ticket subject on the shard currently simulating the connection.
        /// Returns false and an empty string for guests, clients, and unavailable or revoked sessions.</summary>
        public bool TryGetUserId(SessionId session, out string userId)
        {
            userId = string.Empty;
            if (!authenticatedActors.TryGetValue(session, out var actor) || !actor ||
                actor.AdmissionRevoked || actor.AdmissionSession != session ||
                !IsServer || !CanSimulate(actor)) return false;

            userId = actor.AdmissionUserId;
            return true;
        }

        public readonly struct ConnectionApprovalRequest
        {
            public readonly SessionId ClientNetworkId;
            public readonly byte[] Payload;
            public readonly bool IsSpectator;
            /// <summary>Issuer-provided subject from UnityTicket. Empty for unticketed joins.</summary>
            public readonly string TicketUserId;

            internal ConnectionApprovalRequest(SessionId id, byte[] payload, bool spectator, string ticketUserId = null)
            {
                ClientNetworkId = id;
                Payload = payload ?? Array.Empty<byte>();
                IsSpectator = spectator;
                TicketUserId = ticketUserId ?? string.Empty;
            }
        }

        public sealed class ConnectionApprovalResponse
        {
            public bool Approved;
            public string Reason = string.Empty;
            public Vector3? Position;
            public Quaternion? Rotation;
            /// <summary>False permits an avatarless loopback session. Native players require an actor.</summary>
            public bool CreatePlayerObject = true;
            /// <summary>Editor Loopback only. Complete on the main thread by clearing Pending last.</summary>
            public bool Pending;
        }

        [SerializeField, Min(1), Tooltip("Seconds to wait for pending Editor Loopback approval. Native shard admission is synchronous.")]
        int loopbackApprovalTimeout = 10;
        internal int LoopbackApprovalTimeout => Mathf.Max(1, loopbackApprovalTimeout);

        Action<ConnectionApprovalRequest, ConnectionApprovalResponse> approvalCallback;
        Func<SessionId, byte[], bool> legacyApproval;

        public Action<ConnectionApprovalRequest, ConnectionApprovalResponse> ConnectionApprovalCallback
        {
            get => approvalCallback;
            set
            {
                if (value != null && (legacyApproval != null || value.GetInvocationList().Length != 1))
                    throw new InvalidOperationException("Assign exactly one connection approval handler.");
                approvalCallback = value;
            }
        }

        /// <summary>Compatibility callback. Clear it before assigning ConnectionApprovalCallback.</summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public Func<SessionId, byte[], bool> ConnectionApproval
        {
            get => legacyApproval;
            set
            {
                if (value != null && (approvalCallback != null || value.GetInvocationList().Length != 1))
                    throw new InvalidOperationException("Assign exactly one connection approval handler.");
                legacyApproval = value;
            }
        }

        /// <summary>Server-side policy rejection. Native ingress does not forward custom text to clients.</summary>
        public event Action<SessionId, string> OnConnectionRejected;

        internal ConnectionApprovalResponse BeginApproval(SessionId id, byte[] payload, bool spectator, string ticketUserId = null)
        {
            var request = new ConnectionApprovalRequest(id, payload, spectator, ticketUserId);
            var response = new ConnectionApprovalResponse();
            try
            {
                if (approvalCallback != null) approvalCallback(request, response);
                else if (legacyApproval != null) response.Approved = legacyApproval(id, request.Payload);
                else if (connectionApproval) response.Reason = "Connection approval handler is missing.";
                else response.Approved = true;
            }
            catch (Exception error)
            {
                Log(LogType.Error, $"Connection approval failed: {error.Message}");
                return new ConnectionApprovalResponse { Reason = "Connection approval failed." };
            }
            return response;
        }

        /// <summary>For synchronous backend providers. Check Approved before admitting or spawning.</summary>
        internal ConnectionApprovalResponse EvaluateConnectionApproval(SessionId id, byte[] payload,
            bool isSpectator = false, bool requiresPlayerObject = true)
        {
            return EvaluateConnectionApproval(id, payload, isSpectator, requiresPlayerObject, null);
        }
        ConnectionApprovalResponse INetworkBackendHost.EvaluateConnectionApproval(SessionId id, byte[] payload,
            bool isSpectator, bool requiresPlayerObject, string ticketUserId)
            => EvaluateConnectionApproval(id, payload, isSpectator, requiresPlayerObject, ticketUserId);

        internal ConnectionApprovalResponse EvaluateConnectionApproval(SessionId id, byte[] payload,
            bool isSpectator, bool requiresPlayerObject, string ticketUserId)
        {
            var response = BeginApproval(id, payload, isSpectator, ticketUserId);
            if (response.Pending)
                response = new ConnectionApprovalResponse { Reason = "This backend requires synchronous connection approval." };
            else if (response.Approved && requiresPlayerObject && !isSpectator && !response.CreatePlayerObject)
                response = new ConnectionApprovalResponse { Reason = "This backend requires a player object." };
            if (!response.Approved) response.Reason = RejectConnection(id, response.Reason);
            return response;
        }

        internal string RejectConnection(SessionId id, string reason)
        {
            if (string.IsNullOrWhiteSpace(reason)) reason = "Connection approval rejected.";
            try { OnConnectionRejected?.Invoke(id, reason); }
            catch (Exception error) { Log(LogType.Error, $"Rejection callback failed: {error.Message}"); }
            return reason;
        }
    }
}
