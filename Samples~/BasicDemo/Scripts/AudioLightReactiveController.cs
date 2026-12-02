using UdonSharp;
using UnityEngine;

namespace MauDevVR.UdonProfiler.Demo
{
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class AudioLightReactiveController : UdonSharpBehaviour
    {
        public MauDevVR.UdonProfiler.UdonProfiler profiler;
        public int baseSampleId = 3;

        [Header("Visualizer Bars")]
        public Transform[] bars;
        public float minBarHeight = 0.15f;
        public float maxBarHeight = 1.85f;
        public float riseSmoothing = 14f;
        public float peakDecaySpeed = 0.75f;
        public int harmonicOctaves = 8;

        private float[] _bandLevels;
        private float[] _bandPeaks;
        private int _barCount;
        private bool _ready;

        private void Start()
        {
            if (profiler != null)
            {
                profiler.RegisterSample(baseSampleId + 0, "AudioLightReactiveController.UpdateVisualizer");
                profiler.RegisterSample(baseSampleId + 1, "AudioLightReactiveController.EvaluateBandEnergy");
                profiler.RegisterSample(baseSampleId + 2, "AudioLightReactiveController.ApplyBarScales");
            }

            if (bars == null || bars.Length == 0) return;

            _barCount = bars.Length;
            _bandLevels = new float[_barCount];
            _bandPeaks = new float[_barCount];
            _ready = true;
        }

        private void Update()
        {
            if (!_ready) return;
            UpdateVisualizer();
        }

        private void UpdateVisualizer()
        {
            if (profiler != null) profiler.BeginSample(baseSampleId + 0);

            float t = Time.time;
            float dt = Time.deltaTime;
            if (dt > 0.05f) dt = 0.05f;
            float blend = Mathf.Clamp01(dt * riseSmoothing);

            for (int i = 0; i < _barCount; i++)
            {
                float target = EvaluateBandEnergy(i, t);
                float smoothed = Mathf.Lerp(_bandLevels[i], target, blend);
                _bandLevels[i] = smoothed;

                float decayedPeak = _bandPeaks[i] - peakDecaySpeed * dt;
                _bandPeaks[i] = smoothed > decayedPeak ? smoothed : decayedPeak;
            }

            ApplyBarScales();

            if (profiler != null) profiler.EndSample(baseSampleId + 0);
        }

        private float EvaluateBandEnergy(int bandIndex, float timeSeconds)
        {
            if (profiler != null) profiler.BeginSample(baseSampleId + 1);

            float sum = 0f;
            float weightSum = 0f;
            float baseFreq = 1.4f + bandIndex * 0.42f;
            int octaves = harmonicOctaves > 0 ? harmonicOctaves : 1;

            for (int h = 1; h <= octaves; h++)
            {
                float weight = 1.0f / h;
                float phase = timeSeconds * baseFreq * h + bandIndex * 0.37f;
                float wave = Mathf.Sin(phase) * 0.5f + 0.5f;
                float pulse = Mathf.Pow(wave, 1.8f);
                sum += pulse * weight;
                weightSum += weight;
            }

            float beat = Mathf.Clamp01(Mathf.Sin(timeSeconds * 4.2f) * 0.35f + 0.75f);
            float normalized = weightSum > 0f ? (sum / weightSum) * beat : 0f;

            if (profiler != null) profiler.EndSample(baseSampleId + 1);
            return normalized;
        }

        private void ApplyBarScales()
        {
            if (profiler != null) profiler.BeginSample(baseSampleId + 2);

            float span = maxBarHeight - minBarHeight;
            for (int i = 0; i < _barCount; i++)
            {
                Transform bar = bars[i];
                if (bar == null) continue;

                float height = minBarHeight + _bandLevels[i] * span;
                Vector3 currentScale = bar.localScale;
                bar.localScale = new Vector3(currentScale.x, height, currentScale.z);
            }

            if (profiler != null) profiler.EndSample(baseSampleId + 2);
        }
    }
}
