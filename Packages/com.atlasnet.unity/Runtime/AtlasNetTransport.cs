using System;
using UnityEngine;

namespace AtlasNet
{
    [DisallowMultipleComponent, AddComponentMenu("AtlasNet/AtlasNet Transport")]
    public sealed class AtlasNetTransport : MonoBehaviour
    {
        [SerializeField] private string address = "127.0.0.1";
        [SerializeField, Range(1, 65535)] private int port = 7777;
        [SerializeField, Tooltip("Use a separate destination for browser clients. Native clients always use Connection Data.")]
        private bool overrideWebSocketEndpoint;
        [SerializeField, Tooltip("Hostname and optional path, for example play.example.com/socket.")]
        private string webSocketAddress = "127.0.0.1";
        [SerializeField, Range(1, 65535)] private int webSocketPort = 5921;
        [SerializeField, Tooltip("Connect via wss. The server or proxy must provide TLS. Required for HTTPS pages.")]
        private bool useSecureWebSockets;
        [SerializeField, Min(1), Tooltip("Seconds to wait for a first session response, including the transport handshake.")]
        private int connectTimeout = 30;
        [SerializeField, Min(0), Tooltip("Seconds without incoming gameplay packets before disconnecting. Zero disables this Unity watchdog.")]
        private int disconnectTimeout = 30;

        public string Address => address;
        public int Port => port;
        public int ConnectTimeout => Mathf.Max(1, connectTimeout);
        public int DisconnectTimeout => Mathf.Max(0, disconnectTimeout);

        public bool OverrideWebSocketEndpoint => overrideWebSocketEndpoint;

        /// <summary>Resolved browser URL, including the selected port and any proxy path.</summary>
        public string WebSocketUrl => overrideWebSocketEndpoint
            ? BuildWebSocketUrl(webSocketAddress, webSocketPort, useSecureWebSockets)
            : BuildWebSocketUrl(address, port);

        internal static string BuildWebSocketUrl(string address, int port, bool? secure = null)
        {
            if (port < 1 || port > 65535) throw new ArgumentOutOfRangeException(nameof(port));
            if (string.IsNullOrWhiteSpace(address)) throw new ArgumentException("Enter a WebSocket host.");
            address = address.Trim();
            bool hasScheme = address.Contains("://");
            if (!hasScheme) address = "ws://" + address;
            if (!Uri.TryCreate(address, UriKind.Absolute, out var endpoint) ||
                (endpoint.Scheme != "http" && endpoint.Scheme != "https" &&
                 endpoint.Scheme != "ws" && endpoint.Scheme != "wss") ||
                endpoint.Host.Length == 0 || endpoint.UserInfo.Length != 0 || endpoint.Fragment.Length != 0)
                throw new ArgumentException("Enter a WebSocket host or URL without credentials or a fragment.");
            bool tls = endpoint.Scheme == "https" || endpoint.Scheme == "wss";
            if (secure.HasValue && hasScheme && secure.Value != tls)
                throw new ArgumentException("The address scheme conflicts with Use Secure WebSockets. Enter a hostname and optional path.");
            return new UriBuilder(endpoint) { Scheme = (secure ?? tls) ? "wss" : "ws", Port = port }.Uri.AbsoluteUri;
        }

        public void SetWebSocketEndpoint(string address, ushort port, bool secure)
        {
            EnsureStopped();
            BuildWebSocketUrl(address, port, secure);
            webSocketAddress = address.Trim();
            webSocketPort = port;
            useSecureWebSockets = secure;
            overrideWebSocketEndpoint = true;
        }

        public void ClearWebSocketEndpoint()
        {
            EnsureStopped();
            overrideWebSocketEndpoint = false;
        }

        private void Reset()
        {
            if (!TryGetComponent<NetworkManager>(out var manager)) return;
            address = manager.localAddress;
            port = manager.port;
        }

        private void EnsureStopped()
        {
            if (TryGetComponent<NetworkManager>(out var manager) && manager.IsRunning)
                throw new InvalidOperationException("Stop networking before changing the endpoint.");
        }

        public void SetConnectionData(string address, ushort port)
        {
            EnsureStopped();
            if (string.IsNullOrWhiteSpace(address)) throw new ArgumentException("Enter a hostname or address.", nameof(address));
            if (port == 0) throw new ArgumentOutOfRangeException(nameof(port));
            this.address = address.Trim();
            this.port = port;
        }
    }
}
