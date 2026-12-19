using AtlasNet;
using UnityEngine;

namespace AtlasNet.Samples.DeveloperReference
{
    public sealed class ProviderExamples : MonoBehaviour
    {
        [SerializeField] NetworkManager manager;
        [SerializeField] WorldBackendProvider backend;
        [SerializeField] NetworkTransportProvider transport;

        // Alternative to assigning Backend Override in the Inspector. Call before startup.
        public void ConfigureBackend() => manager.SetBackend(backend);

        // Separate example: a custom backend must create, poll and dispose its own transport.
        // The native backend does not consume this provider.
        public void TestEcho()
        {
            using var adapter = transport.CreateTransport(manager, false);
            adapter.Received += (peer, data) => Debug.Log($"Echo from {peer}: {data.Length} bytes");
            adapter.Poll();
            adapter.SendToServer(new byte[] { 42 });
            adapter.Poll();
        }
    }
}
