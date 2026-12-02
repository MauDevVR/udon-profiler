using System.Diagnostics;
using UdonSharp;
using UnityEngine;

namespace MauDevVR.UdonProfiler
{
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class UdonProfiler : UdonSharpBehaviour
    {
        public const int MaxCapacity = 256;
        public const int MaxSpikes = 32;
        public const int MaxFlameEvents = 128;
        public const int MaxCallStackDepth = 16;

        [Tooltip("Fixed capacity of sample slots (clamped 1..256 at init).")]
        public int maxSamples = 128;

        [Tooltip("Optional sample names indexed by sample ID.")]
        public string[] sampleNames;

        [Tooltip("Single-call duration threshold (ms) to record in the spike ring buffer (<= 0 disables).")]
        public double spikeThresholdMs = 2.0;

        [Tooltip("Records per-frame parent-child call spans for the Flamegraph view (disable for lowest overhead).")]
        public bool enableFlamegraph = true;

        public bool isPaused;

        [HideInInspector] public int sampleCount;
        [HideInInspector] public int[] callCounts;
        [HideInInspector] public double[] totalMs;
        [HideInInspector] public double[] averageMs;
        [HideInInspector] public double[] maxMs;
        [HideInInspector] public double[] lastFrameMs;
        [HideInInspector] public int[] lastFrameCalls;
        [HideInInspector] public double[] currentFrameMs;
        [HideInInspector] public int[] currentFrameCalls;
        [HideInInspector] public int totalFramesProfiled;
        [HideInInspector] public double totalLastFrameMs;
        [HideInInspector] public double estimatedOverheadUs;
        [HideInInspector] public int[] spikeSampleIds;
        [HideInInspector] public double[] spikeMs;
        [HideInInspector] public int[] spikeFrames;
        [HideInInspector] public int spikeHead;
        [HideInInspector] public int spikeCount;
        [HideInInspector] public int totalSpikesRecorded;
        [HideInInspector] public int[] lastFlameSampleIds;
        [HideInInspector] public double[] lastFlameStartMs;
        [HideInInspector] public double[] lastFlameDurationMs;
        [HideInInspector] public int[] lastFlameDepth;
        [HideInInspector] public int[] lastFlameParentIdx;
        [HideInInspector] public int lastFlameCount;
        [HideInInspector] public double lastFlameSpanMs;

        private bool _initialized;
        private int _capacity;
        private int _lastFrameCount;
        private Stopwatch _stopwatch;
        private double _ticksToMs;
        private double[] _startMs;
        private int[] _nestingDepth;
        private int[] _curFlameSampleIds;
        private double[] _curFlameStartMs;
        private double[] _curFlameDurationMs;
        private int[] _curFlameDepth;
        private int[] _curFlameParentIdx;
        private int _curFlameCount;
        private double _curFrameOriginMs;
        private int[] _callStackEventIdx;
        private int _callStackTop;

        private void Start()
        {
            EnsureInitialized();
        }

        private void Update()
        {
            if (!_initialized || isPaused) return;
            AdvanceFrameIfNeeded();
        }

        public void EnsureInitialized()
        {
            if (_initialized) return;

            int cap = maxSamples;
            if (cap < 1) cap = 1;
            if (cap > MaxCapacity) cap = MaxCapacity;
            _capacity = cap;

            string[] existing = sampleNames;
            sampleNames = new string[cap];
            int existingCount = existing != null ? existing.Length : 0;
            int highestNamed = 0;
            for (int i = 0; i < cap; i++)
            {
                if (i < existingCount && !string.IsNullOrEmpty(existing[i]))
                {
                    sampleNames[i] = existing[i];
                    highestNamed = i + 1;
                }
                else
                {
                    sampleNames[i] = "Sample " + i;
                }
            }
            if (highestNamed > sampleCount) sampleCount = highestNamed;

            callCounts = new int[cap];
            totalMs = new double[cap];
            averageMs = new double[cap];
            maxMs = new double[cap];
            lastFrameMs = new double[cap];
            lastFrameCalls = new int[cap];
            currentFrameMs = new double[cap];
            currentFrameCalls = new int[cap];
            _startMs = new double[cap];
            _nestingDepth = new int[cap];
            spikeSampleIds = new int[MaxSpikes];
            spikeMs = new double[MaxSpikes];
            spikeFrames = new int[MaxSpikes];
            lastFlameSampleIds = new int[MaxFlameEvents];
            lastFlameStartMs = new double[MaxFlameEvents];
            lastFlameDurationMs = new double[MaxFlameEvents];
            lastFlameDepth = new int[MaxFlameEvents];
            lastFlameParentIdx = new int[MaxFlameEvents];
            _curFlameSampleIds = new int[MaxFlameEvents];
            _curFlameStartMs = new double[MaxFlameEvents];
            _curFlameDurationMs = new double[MaxFlameEvents];
            _curFlameDepth = new int[MaxFlameEvents];
            _curFlameParentIdx = new int[MaxFlameEvents];
            _callStackEventIdx = new int[MaxCallStackDepth];

            _stopwatch = new Stopwatch();
            _stopwatch.Start();
            double freq = (double)Stopwatch.Frequency;
            _ticksToMs = freq > 0.0 ? (1000.0 / freq) : 0.0001;

            const int calibIterations = 64;
            long calStart = _stopwatch.ElapsedTicks;
            double calDummy = 0.0;
            for (int i = 0; i < calibIterations; i++)
            {
                double t0 = _stopwatch.ElapsedTicks * _ticksToMs;
                double t1 = _stopwatch.ElapsedTicks * _ticksToMs;
                calDummy += (t1 - t0);
            }
            long calEnd = _stopwatch.ElapsedTicks;
            double calTotalUs = ((calEnd - calStart) * _ticksToMs) * 1000.0;
            estimatedOverheadUs = calTotalUs / calibIterations;
            if (calDummy < -1.0) estimatedOverheadUs = 0.0;

            _lastFrameCount = Time.frameCount;
            _initialized = true;
        }

        public void RegisterSample(int id, string sampleName)
        {
            if (!_initialized) EnsureInitialized();
            if (id < 0 || id >= _capacity) return;

            if (!string.IsNullOrEmpty(sampleName))
            {
                sampleNames[id] = sampleName;
            }
            if (id >= sampleCount) sampleCount = id + 1;
        }

        public string GetSampleName(int id)
        {
            if (!_initialized) EnsureInitialized();
            if (id < 0 || id >= _capacity) return "";
            return sampleNames[id];
        }

        public void BeginSample(int id)
        {
            if (isPaused) return;
            if (!_initialized) EnsureInitialized();
            if (id < 0 || id >= _capacity) return;

            AdvanceFrameIfNeeded();
            if (id >= sampleCount) sampleCount = id + 1;

            double nowMs = _stopwatch.ElapsedTicks * _ticksToMs;

            int depth = _nestingDepth[id];
            _nestingDepth[id] = depth + 1;
            if (depth == 0)
            {
                _startMs[id] = nowMs;
            }

            if (enableFlamegraph && _curFlameCount < MaxFlameEvents && _callStackTop < MaxCallStackDepth)
            {
                if (_curFlameCount == 0)
                {
                    _curFrameOriginMs = nowMs;
                }
                int evIdx = _curFlameCount++;
                _curFlameSampleIds[evIdx] = id;
                _curFlameStartMs[evIdx] = nowMs - _curFrameOriginMs;
                _curFlameDurationMs[evIdx] = 0.0;
                _curFlameDepth[evIdx] = _callStackTop;
                _curFlameParentIdx[evIdx] = _callStackTop > 0 ? _callStackEventIdx[_callStackTop - 1] : -1;
                _callStackEventIdx[_callStackTop++] = evIdx;
            }
        }

        public void EndSample(int id)
        {
            if (isPaused || !_initialized) return;
            if (id < 0 || id >= _capacity) return;

            double nowMs = _stopwatch.ElapsedTicks * _ticksToMs;

            if (enableFlamegraph && _callStackTop > 0)
            {
                int evIdx = _callStackEventIdx[--_callStackTop];
                double dur = (nowMs - _curFrameOriginMs) - _curFlameStartMs[evIdx];
                if (dur < 0.0) dur = 0.0;
                _curFlameDurationMs[evIdx] = dur;
            }

            int depth = _nestingDepth[id];
            if (depth <= 0) return;

            depth--;
            _nestingDepth[id] = depth;
            if (depth > 0) return;

            double elapsed = nowMs - _startMs[id];
            if (elapsed < 0.0) elapsed = 0.0;

            AdvanceFrameIfNeeded();

            int calls = callCounts[id] + 1;
            callCounts[id] = calls;
            double tot = totalMs[id] + elapsed;
            totalMs[id] = tot;
            averageMs[id] = tot / calls;
            if (elapsed > maxMs[id]) maxMs[id] = elapsed;

            if (spikeThresholdMs > 0.0 && elapsed >= spikeThresholdMs)
            {
                spikeSampleIds[spikeHead] = id;
                spikeMs[spikeHead] = elapsed;
                spikeFrames[spikeHead] = Time.frameCount;
                spikeHead = (spikeHead + 1) % MaxSpikes;
                if (spikeCount < MaxSpikes) spikeCount++;
                totalSpikesRecorded++;
            }

            currentFrameMs[id] += elapsed;
            currentFrameCalls[id]++;
        }

        public void SetPaused(bool paused)
        {
            if (!_initialized) EnsureInitialized();
            isPaused = paused;
            int count = sampleCount;
            for (int i = 0; i < count; i++)
            {
                _nestingDepth[i] = 0;
            }
            _curFlameCount = 0;
            _callStackTop = 0;
            if (!paused)
            {
                _lastFrameCount = Time.frameCount;
            }
        }

        public void TogglePause()
        {
            SetPaused(!isPaused);
        }

        public void ResetStats()
        {
            if (!_initialized) EnsureInitialized();
            int count = _capacity;
            for (int i = 0; i < count; i++)
            {
                callCounts[i] = 0;
                totalMs[i] = 0.0;
                averageMs[i] = 0.0;
                maxMs[i] = 0.0;
                lastFrameMs[i] = 0.0;
                lastFrameCalls[i] = 0;
                currentFrameMs[i] = 0.0;
                currentFrameCalls[i] = 0;
                _startMs[i] = 0.0;
                _nestingDepth[i] = 0;
            }
            totalFramesProfiled = 0;
            totalLastFrameMs = 0.0;
            spikeHead = 0;
            spikeCount = 0;
            totalSpikesRecorded = 0;
            _curFlameCount = 0;
            _callStackTop = 0;
            lastFlameCount = 0;
            lastFlameSpanMs = 0.0;
            _lastFrameCount = Time.frameCount;
        }

        private void AdvanceFrameIfNeeded()
        {
            int frame = Time.frameCount;
            if (frame == _lastFrameCount) return;

            int delta = frame - _lastFrameCount;
            int count = sampleCount;
            double sum = 0.0;
            for (int i = 0; i < count; i++)
            {
                if (delta == 1)
                {
                    double fms = currentFrameMs[i];
                    lastFrameMs[i] = fms;
                    lastFrameCalls[i] = currentFrameCalls[i];
                    sum += fms;
                }
                else
                {
                    lastFrameMs[i] = 0.0;
                    lastFrameCalls[i] = 0;
                }
                currentFrameMs[i] = 0.0;
                currentFrameCalls[i] = 0;
            }

            if (enableFlamegraph && delta == 1)
            {
                int fc = _curFlameCount;
                double maxEnd = 0.0;
                for (int i = 0; i < fc; i++)
                {
                    lastFlameSampleIds[i] = _curFlameSampleIds[i];
                    double st = _curFlameStartMs[i];
                    double dur = _curFlameDurationMs[i];
                    lastFlameStartMs[i] = st;
                    lastFlameDurationMs[i] = dur;
                    lastFlameDepth[i] = _curFlameDepth[i];
                    lastFlameParentIdx[i] = _curFlameParentIdx[i];
                    double end = st + dur;
                    if (end > maxEnd) maxEnd = end;
                }
                lastFlameCount = fc;
                lastFlameSpanMs = maxEnd;
            }
            else
            {
                lastFlameCount = 0;
                lastFlameSpanMs = 0.0;
            }
            _curFlameCount = 0;
            _callStackTop = 0;

            totalLastFrameMs = sum;
            totalFramesProfiled++;
            _lastFrameCount = frame;
        }
    }
}
