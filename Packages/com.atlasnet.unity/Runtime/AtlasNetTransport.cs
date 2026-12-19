using System;
using UnityEngine;

namespace AtlasNet
{
    [DisallowMultipleComponent, AddComponentMenu("AtlasNet/AtlasNet Transport")]
    public sealed class AtlasNetTransport : MonoBehaviour
    {
        [SerializeField] private string address = "127.0.0.1";
        [SerializeField, Range(1, 65535)] private int port = 7777;
        [SerializeField, Min(1), Tooltip("Seconds to wait for a first session response, including the transport handshake.")]
        private int connectTimeout = 30;
        [SerializeField, Min(0), Tooltip("Seconds without incoming gameplay packets before disconnecting. Zero disables this Unity watchdog.")]
        private int disconnectTimeout = 30;

        public string Address => address;
        public int Port => port;
        public int ConnectTimeout => Mathf.Max(1, connectTimeout);
        public int DisconnectTimeout => Mathf.Max(0, disconnectTimeout);

        private void Reset()
        {
            if (!TryGetComponent<NetworkManager>(out var manager)) return;
            address = manager.localAddress;
            port = manager.port;
        }

        public void SetConnectionData(string address, ushort port)
        {
            if (TryGetComponent<NetworkManager>(out var manager) && manager.IsRunning)
                throw new InvalidOperationException("Stop networking before changing the endpoint.");
            if (string.IsNullOrWhiteSpace(address)) throw new ArgumentException("Enter a hostname or address.", nameof(address));
            if (port == 0) throw new ArgumentOutOfRangeException(nameof(port));
            this.address = address.Trim();
            this.port = port;
        }
    }
}
