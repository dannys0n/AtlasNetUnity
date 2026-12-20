using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AtlasNet.Samples.Soccer
{
    public sealed class SoccerHud : MonoBehaviour
    {
        [SerializeField] TMP_Text blueScore, orangeScore, clock;
        [SerializeField] Button wave;
        [SerializeField] SoccerStick stick;
        SoccerPlayer player;
        long second = -1;
        int blue = -1, orange = -1;

        void Awake() => wave.onClick.AddListener(() =>
        {
            if (player && player.IsSpawned && player.IsOwner) player.RequestWave();
        });

        public void Display(SoccerMatch match, SoccerPlayer local)
        {
            player = local;
            bool playing = player && player.IsSpawned && player.IsOwner;
            wave.gameObject.SetActive(playing);
            stick.gameObject.SetActive(playing);
            int nextBlue = match ? match.BlueScore.Value : 0;
            int nextOrange = match ? match.OrangeScore.Value : 0;
            if (blue != nextBlue) blueScore.SetText("{0}", blue = nextBlue);
            if (orange != nextOrange) orangeScore.SetText("{0}", orange = nextOrange);
            var now = DateTime.Now;
            if (now.Ticks / TimeSpan.TicksPerSecond == second) return;
            second = now.Ticks / TimeSpan.TicksPerSecond;
            clock.text = now.ToString("HH:mm:ss");
        }
    }
}
