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

        public void Leave() => manager.Shutdown();
    }
}
