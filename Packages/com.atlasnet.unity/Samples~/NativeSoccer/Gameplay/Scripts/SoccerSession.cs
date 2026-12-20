using System;
using AtlasNet;
using UnityEngine;
using UnityEngine.EventSystems;

namespace AtlasNet.Samples.Soccer
{
    [DefaultExecutionOrder(100)]
    public sealed class SoccerSession : MonoBehaviour
    {
        public static readonly Color Blue = new(.12f, .48f, 1f);
        public static readonly Color Orange = new(1f, .4f, .07f);
        public NetworkManager manager;
        public NetworkObject ballPrefab;
        [SerializeField] SoccerHud hudPrefab;
        Camera view;
        SoccerHud hud;
        SoccerPlayer local;
        SoccerMatch match;
        bool createdBall;
        float nextBallSpawnAttempt;
        public Func<bool> TryClaimInitialBall { get; set; }
        public Action ReleaseInitialBallClaim { get; set; }

        void Update()
        {
            if (!manager.IsRunning)
            {
                if (hud) hud.gameObject.SetActive(false);
                local = null;
                match = null;
                createdBall = false;
                nextBallSpawnAttempt = 0;
                return;
            }
            if (!match || !match.IsSpawned)
            {
                match = null;
                foreach (var obj in manager.SpawnedObjects)
                    if (obj.TryGetComponent(out SoccerMatch found)) { match = found; break; }
            }
            if (manager.IsServer) TrySpawnBall();
            if (!manager.IsConnectedClient) return;
            if (!hud)
            {
                view = Camera.main;
                hud = Instantiate(hudPrefab, transform);
                if (!FindAnyObjectByType<EventSystem>())
                    new GameObject("Soccer EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
            }
            if (!local || !local.IsSpawned || !local.IsOwner)
            {
                local = null;
                foreach (var obj in manager.SpawnedObjects)
                    if (obj.IsOwner && obj.TryGetComponent(out SoccerPlayer player)) { local = player; break; }
            }
            hud.gameObject.SetActive(true);
            hud.Display(match, local);
        }

        // Only the shard holding the initial claim creates the match ball.
        void TrySpawnBall()
        {
            if (manager.IsWorker || match || createdBall || Time.unscaledTime < nextBallSpawnAttempt) return;
            nextBallSpawnAttempt = Time.unscaledTime + 1f;
            bool claimed = false;
            try
            {
                claimed = TryClaimInitialBall?.Invoke() ?? false;
                if (TryClaimInitialBall == null || claimed)
                {
                    float radius = ballPrefab.GetComponent<SoccerBall>().ContactRadius;
                    match = manager.Spawn(ballPrefab, new Vector3(0, radius, 0), Quaternion.identity).GetComponent<SoccerMatch>();
                    createdBall = true;
                }
            }
            catch (Exception error)
            {
                Debug.LogException(error, this);
                if (claimed) ReleaseInitialBallClaim?.Invoke();
            }
        }

        void LateUpdate()
        {
            if (!view || !local || !local.IsSpawned || !manager.IsClient) return;
            SoccerCameraFraming.Follow(view, local.transform.position, new Vector3(0, 32, -26), Quaternion.Euler(51, 0, 0));
        }
    }
}
