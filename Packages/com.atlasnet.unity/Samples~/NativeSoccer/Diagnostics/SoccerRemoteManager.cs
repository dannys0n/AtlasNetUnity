using AtlasNet;
using UnityEngine;

public sealed class SoccerRemoteManager : MonoBehaviour
{
    NativeSoccerSpectator spectator;
    NetworkManager manager;
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
    NativeSoccerLoadClients clients;
    int pendingCount;
    float nextReport;
    bool report;

    public void EnableLoadTesting(string address, int port, float radius, int count)
    {
        clients = new NativeSoccerLoadClients(address, port, manager.TickRate, radius);
        pendingCount = count;
        report = count > 0;
    }

    void Update()
    {
        if (clients == null) return;
        if (pendingCount > 0 && manager.IsConnectedClient)
        {
            clients.SetTarget(pendingCount);
            pendingCount = 0;
        }
        if (report && Time.unscaledTime >= nextReport)
        {
            nextReport = Time.unscaledTime + 3;
            Debug.Log(clients.Status);
        }
    }
#endif

    public void Initialize(NetworkManager manager, Camera camera, Material regions, string joinUrl, string httpsUrl)
    {
        this.manager = manager;
        spectator = new NativeSoccerSpectator(manager, camera, regions, joinUrl, httpsUrl);
    }

    void LateUpdate()
    {
        if (manager && manager.IsRunning) spectator.Update();
    }

    public void DrawControls()
    {
        spectator.DrawControls();
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
        clients?.DrawControls(manager.IsConnectedClient);
#endif
    }

    public void DrawJoinCode() => spectator.DrawJoinCode();

    void OnDestroy()
    {
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
        clients?.Dispose();
#endif
        spectator?.Dispose();
    }
}
