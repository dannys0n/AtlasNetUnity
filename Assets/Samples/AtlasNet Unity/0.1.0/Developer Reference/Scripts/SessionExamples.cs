using AtlasNet;
using UnityEngine;

namespace AtlasNet.Samples.DeveloperReference
{
    // Call one startup path from your own menu, after the manager is configured.
    public sealed class SessionExamples : MonoBehaviour
    {
        [SerializeField] NetworkManager manager;

        public void StartLocal()
        {
            // Disable Start Automatically for manual setup.
            if (manager.UsesEditorLoopback && !manager.IsRunning)
                manager.StartHost();
        }

        public void Connect(string address, int port)
        {
            if (manager.UsesEditorLoopback || manager.IsRunning) return;
            manager.ConfigureConnection(address, port);
            manager.StartClient();
        }

        // Configure before StartClient. Browser builds select the override automatically.
        public void ConnectWithWebEndpoint(string nativeHost, ushort udpPort,
            string webHost, ushort webPort, bool secure)
        {
            if (manager.UsesEditorLoopback || manager.IsRunning) return;
            manager.ConfigureConnection(nativeHost, udpPort);
            manager.NetworkTransport.SetWebSocketEndpoint(webHost, webPort, secure);
            manager.StartClient();
        }

        // Call after shutdown to share Connection Data again.
        public void UseSharedEndpoint() => manager.NetworkTransport.ClearWebSocketEndpoint();

        public void Leave() => manager.Shutdown();
    }
}
