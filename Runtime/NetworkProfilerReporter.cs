using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

namespace MauDevVR.UdonProfiler
{
    [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
    public class NetworkProfilerReporter : UdonSharpBehaviour
    {
        public UdonProfiler profiler;
        public bool enableSync;
        public float syncIntervalSeconds = 2.0f;

        [UdonSynced] public int syncedPlayerId = -1;
        [UdonSynced] public float syncedFrameMs;
        [UdonSynced] public float syncedTopMethodMs;
        [UdonSynced] public int syncedTopSampleId = -1;
        [UdonSynced] public int syncedSpikeCount;
        [UdonSynced] public float syncedOverheadUs;
        [UdonSynced] public bool syncedIsQuest;

        [HideInInspector] public string cachedPlayerName = "";
        [HideInInspector] public bool hasData;

        private float _timer;

        private void Start()
        {
            RefreshLocalName();
        }

        private void Update()
        {
            if (!enableSync || profiler == null) return;
            VRCPlayerApi local = Networking.LocalPlayer;
            if (local == null || !local.IsValid()) return;
            if (!Networking.IsOwner(gameObject)) return;

            float interval = syncIntervalSeconds >= 1.0f ? syncIntervalSeconds : 1.0f;
            _timer += Time.unscaledDeltaTime;
            if (_timer < interval) return;
            _timer = 0f;

            profiler.EnsureInitialized();
            syncedPlayerId = local.playerId;
            syncedFrameMs = (float)profiler.totalLastFrameMs;
            syncedSpikeCount = profiler.totalSpikesRecorded;
            syncedOverheadUs = (float)profiler.estimatedOverheadUs;
#if UNITY_ANDROID
            syncedIsQuest = true;
#else
            syncedIsQuest = false;
#endif
            int count = profiler.sampleCount;
            int topId = -1;
            double topMs = -1.0;
            for (int i = 0; i < count; i++)
            {
                if (profiler.callCounts[i] <= 0) continue;
                if (profiler.lastFrameMs[i] > topMs)
                {
                    topMs = profiler.lastFrameMs[i];
                    topId = i;
                }
            }
            syncedTopSampleId = topId;
            syncedTopMethodMs = topId >= 0 ? (float)topMs : 0f;
            cachedPlayerName = local.displayName;
            hasData = true;
            RequestSerialization();
        }

        public override void OnDeserialization()
        {
            RefreshLocalName();
            hasData = syncedPlayerId >= 0;
        }

        private void RefreshLocalName()
        {
            if (syncedPlayerId < 0) return;
            VRCPlayerApi p = VRCPlayerApi.GetPlayerById(syncedPlayerId);
            if (p != null && p.IsValid())
            {
                cachedPlayerName = p.displayName;
            }
        }
    }
}
