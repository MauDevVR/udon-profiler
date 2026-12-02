using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;
using VRC.Udon;

namespace MauDevVR.UdonProfiler.Editor
{
    public class ProfilerWindow : EditorWindow
    {
        private const int HistoryCapacity = 180;
        private const double PollIntervalSeconds = 0.1;

        private const double BudgetPc90HzMs = 11.11;
        private const double BudgetQuest72HzMs = 13.89;

        public enum GraphView
        {
            Timeline,
            Flamegraph,
            Breakdown,
            Histogram,
            Hotspots,
            Network
        }

        private static readonly string[] GraphTabLabels =
        {
            "Timeline",
            "Flamegraph",
            "Breakdown",
            "Histogram",
            "Hotspots",
            "Network"
        };

        public enum SortColumn
        {
            Name,
            Calls,
            TotalMs,
            AvgMs,
            MaxMs,
            LastFrameMs,
            BudgetPercent
        }

        [Serializable]
        public class SampleRow
        {
            public int id;
            public string name;
            public int calls;
            public double total_ms;
            public double avg_ms;
            public double max_ms;
            public double last_frame_ms;
            public int last_frame_calls;
        }

        [Serializable]
        public class SpikeEntry
        {
            public int frame;
            public int sampleId;
            public string sampleName;
            public double duration_ms;
        }

        [Serializable]
        public class FlameSpanEntry
        {
            public int index;
            public int sampleId;
            public string sampleName;
            public double start_ms;
            public double duration_ms;
            public double self_ms;
            public int depth;
            public int parentIndex;
        }

        [Serializable]
        public class NetworkPlayerEntry
        {
            public int playerId;
            public string playerName;
            public bool isQuest;
            public double frame_ms;
            public int topSampleId;
            public string topMethodName;
            public double topMethod_ms;
            public int spikeCount;
            public double overhead_us;
            public bool syncEnabled;
        }

        [Serializable]
        public class ExportPayload
        {
            public string capturedAtUtc;
            public string unityVersion;
            public int totalFramesProfiled;
            public double totalLastFrameMs;
            public double targetBudgetMs;
            public double estimatedOverheadUs;
            public double spikeThresholdMs;
            public int totalSpikesRecorded;
            public bool isPaused;
            public SampleRow[] samples;
            public SpikeEntry[] spikes;
            public FlameSpanEntry[] flamegraph;
            public NetworkPlayerEntry[] networkPlayers;
        }

        private UdonProfiler _targetProfiler;
        private readonly List<SampleRow> _rows = new List<SampleRow>();
        private readonly List<SampleRow> _filteredRows = new List<SampleRow>();
        private readonly List<SpikeEntry> _spikes = new List<SpikeEntry>();
        private readonly List<FlameSpanEntry> _flameSpans = new List<FlameSpanEntry>();
        private readonly List<NetworkPlayerEntry> _networkPlayers = new List<NetworkPlayerEntry>();
        private readonly double[] _history = new double[HistoryCapacity];

        private int _historyHead;
        private int _historyCount;
        private int _lastRecordedFrame = -1;
        private double _lastPollTime;
        private bool _wasPlaying;

        private bool _isPaused;
        private int _totalFramesProfiled;
        private double _totalLastFrameMs;
        private double _estimatedOverheadUs;
        private double _spikeThresholdMs = 2.0;
        private int _totalSpikesRecorded;
        private double _lastFlameSpanMs;
        private bool _flamegraphEnabled = true;

        private GraphView _graphView = GraphView.Timeline;
        private SortColumn _sortColumn = SortColumn.LastFrameMs;
        private bool _sortDescending = true;
        private string _searchFilter = "";
        private bool _hideZeroCalls = true;
        private bool _groupByScript;
        private bool _questBudgetMode;
        private double _targetBudgetMs = BudgetPc90HzMs;
        private bool _showSpikes;
        private int _selectedSampleId = -1;
        private Vector2 _scrollPos;
        private Vector2 _spikesScrollPos;
        private Vector2 _flameTreeScrollPos;

        [MenuItem("Tools/Udon Profiler/Profiler Window", priority = 0)]
        public static void OpenWindow()
        {
            ProfilerWindow win = GetWindow<ProfilerWindow>("Udon Profiler");
            win.minSize = new Vector2(640f, 380f);
            win.Show();
        }

        private void OnEnable()
        {
            _wasPlaying = EditorApplication.isPlaying;
            EditorApplication.update -= OnEditorUpdate;
            EditorApplication.update += OnEditorUpdate;
            TryAutoFindProfiler();
        }

        private void OnDisable()
        {
            EditorApplication.update -= OnEditorUpdate;
        }

        private void OnEditorUpdate()
        {
            bool playing = EditorApplication.isPlaying;
            if (playing && !_wasPlaying)
            {
                ClearLocalSnapshot();
            }
            _wasPlaying = playing;

            if (!playing) return;

            double now = EditorApplication.timeSinceStartup;
            if (now - _lastPollTime < PollIntervalSeconds) return;
            _lastPollTime = now;

            if (PollProfilerData())
            {
                Repaint();
            }
        }

        private void OnGUI()
        {
            DrawToolbar();
            DrawStatusAndFilters();
            DrawGraphTabsAndView();
            DrawTableHeader();
            DrawTableRows();
            DrawSpikesSection();
        }

        private void DrawToolbar()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);

            EditorGUILayout.LabelField("Profiler", GUILayout.Width(48f));
            UdonProfiler picked = (UdonProfiler)EditorGUILayout.ObjectField(
                _targetProfiler, typeof(UdonProfiler), true, GUILayout.MinWidth(150f), GUILayout.MaxWidth(240f));
            if (picked != _targetProfiler)
            {
                _targetProfiler = picked;
                ClearLocalSnapshot();
                if (EditorApplication.isPlaying) PollProfilerData();
            }

            if (GUILayout.Button("Find", EditorStyles.toolbarButton, GUILayout.Width(42f)))
            {
                TryAutoFindProfiler();
                if (EditorApplication.isPlaying) PollProfilerData();
            }

            GUILayout.Space(8f);

            UdonBehaviour backing = GetBackingUdonBehaviour();
            bool canControlLive = EditorApplication.isPlaying && backing != null;

            GUI.enabled = canControlLive;
            if (GUILayout.Button(_isPaused ? "Resume" : "Pause", EditorStyles.toolbarButton, GUILayout.Width(64f)))
            {
                backing.SendCustomEvent("TogglePause");
                PollProfilerData();
            }

            if (GUILayout.Button("Reset", EditorStyles.toolbarButton, GUILayout.Width(52f)))
            {
                backing.SendCustomEvent("ResetStats");
                ClearLocalSnapshot();
                PollProfilerData();
            }

            GUILayout.FlexibleSpace();

            GUI.enabled = _rows.Count > 0;
            if (GUILayout.Button("Export CSV", EditorStyles.toolbarButton, GUILayout.Width(82f)))
            {
                ExportCsv();
            }
            if (GUILayout.Button("Export JSON", EditorStyles.toolbarButton, GUILayout.Width(86f)))
            {
                ExportJson();
            }
            GUI.enabled = true;

            EditorGUILayout.EndHorizontal();
        }

        private void DrawStatusAndFilters()
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);

            EditorGUILayout.BeginHorizontal();
            string modeBadge = EditorApplication.isPlaying ? "[PLAYING]" : "[EDIT MODE]";
            string stateBadge = _isPaused ? "[PAUSED]" : "[RUNNING]";
            double totalPct = _targetBudgetMs > 0.0 ? (_totalLastFrameMs / _targetBudgetMs * 100.0) : 0.0;
            string status = string.Format(
                CultureInfo.InvariantCulture,
                "{0}  {1}   Frames: {2}   Frame: {3:F3} ms ({4:F1}%)   Floor: ~{5:F1} us/call",
                modeBadge, stateBadge, _totalFramesProfiled, _totalLastFrameMs, totalPct, _estimatedOverheadUs);
            EditorGUILayout.LabelField(status, EditorStyles.miniLabel);

            GUILayout.FlexibleSpace();

            int budgetIdx = _questBudgetMode ? 1 : 0;
            int newBudgetIdx = EditorGUILayout.Popup(
                budgetIdx,
                new[] { "PC 90Hz (11.11ms)", "Quest 72Hz (13.89ms)" },
                EditorStyles.toolbarPopup,
                GUILayout.Width(142f));
            if (newBudgetIdx != budgetIdx)
            {
                _questBudgetMode = newBudgetIdx == 1;
                _targetBudgetMs = _questBudgetMode ? BudgetQuest72HzMs : BudgetPc90HzMs;
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("Filter:", GUILayout.Width(36f));
            string newFilter = EditorGUILayout.TextField(_searchFilter, EditorStyles.toolbarSearchField, GUILayout.MinWidth(140f), GUILayout.MaxWidth(260f));
            if (newFilter != _searchFilter)
            {
                _searchFilter = newFilter;
                RebuildFilteredRows();
            }

            GUILayout.FlexibleSpace();

            bool newGroup = GUILayout.Toggle(_groupByScript, "Group by Script", GUILayout.Width(112f));
            if (newGroup != _groupByScript)
            {
                _groupByScript = newGroup;
                if (_groupByScript && _selectedSampleId >= 0) SetSelectedSample(-1);
                RebuildFilteredRows();
            }

            bool newHideZero = GUILayout.Toggle(_hideZeroCalls, "Hide 0 calls", GUILayout.Width(94f));
            if (newHideZero != _hideZeroCalls)
            {
                _hideZeroCalls = newHideZero;
                RebuildFilteredRows();
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.EndVertical();
        }

        private void DrawGraphTabsAndView()
        {
            EditorGUILayout.BeginHorizontal();
            _graphView = (GraphView)GUILayout.Toolbar((int)_graphView, GraphTabLabels, EditorStyles.toolbarButton);
            EditorGUILayout.EndHorizontal();

            switch (_graphView)
            {
                case GraphView.Flamegraph:
                    DrawFlamegraphView();
                    break;
                case GraphView.Breakdown:
                    DrawBreakdownView();
                    break;
                case GraphView.Histogram:
                    DrawHistogramView();
                    break;
                case GraphView.Hotspots:
                    DrawHotspotsView();
                    break;
                case GraphView.Network:
                    DrawNetworkView();
                    break;
                default:
                    DrawTimelineGraph();
                    break;
            }
        }

        private void DrawTimelineGraph()
        {
            Rect outer = GUILayoutUtility.GetRect(10f, 120f, GUILayout.ExpandWidth(true));
            outer.x += 4f;
            outer.width -= 8f;
            outer.y += 2f;
            outer.height -= 4f;

            EditorGUI.DrawRect(outer, new Color(0.11f, 0.12f, 0.15f, 1f));

            double peak = 1.0;
            double latest = 0.0;
            for (int i = 0; i < _historyCount; i++)
            {
                double val = GetHistoryAt(i);
                if (val > peak) peak = val;
                if (i == _historyCount - 1) latest = val;
            }
            if (peak < 16.0) peak = 16.0;

            DrawBudgetLine(outer, peak, BudgetPc90HzMs,
                _questBudgetMode ? new Color(0.35f, 0.75f, 0.45f, 0.22f) : new Color(0.35f, 0.90f, 0.50f, 0.70f));
            DrawBudgetLine(outer, peak, BudgetQuest72HzMs,
                _questBudgetMode ? new Color(0.95f, 0.75f, 0.25f, 0.75f) : new Color(0.90f, 0.70f, 0.25f, 0.22f));

            if (_historyCount > 0)
            {
                float barWidth = outer.width / HistoryCapacity;
                int startSlot = HistoryCapacity - _historyCount;
                Vector3[] avgLine = Event.current.type == EventType.Repaint ? new Vector3[_historyCount] : null;
                double runningSum = 0.0;
                const int windowSize = 15;

                for (int i = 0; i < _historyCount; i++)
                {
                    double ms = GetHistoryAt(i);
                    float ratio = Mathf.Clamp01((float)(ms / peak));
                    float barH = Mathf.Max(1f, ratio * (outer.height - 22f));
                    float xCenter = outer.x + (startSlot + i + 0.5f) * barWidth;
                    Rect bar = new Rect(
                        outer.x + (startSlot + i) * barWidth,
                        outer.yMax - barH,
                        Mathf.Max(1f, barWidth - 0.5f),
                        barH);

                    Color barColor;
                    if (ms > _targetBudgetMs) barColor = new Color(0.88f, 0.28f, 0.28f, 0.85f);
                    else if (ms >= _targetBudgetMs * 0.5) barColor = new Color(0.92f, 0.68f, 0.22f, 0.85f);
                    else barColor = new Color(0.28f, 0.78f, 0.46f, 0.85f);

                    EditorGUI.DrawRect(bar, barColor);

                    runningSum += ms;
                    if (i >= windowSize) runningSum -= GetHistoryAt(i - windowSize);
                    if (avgLine != null)
                    {
                        int countInWin = i < windowSize ? (i + 1) : windowSize;
                        double ma = runningSum / countInWin;
                        float maRatio = Mathf.Clamp01((float)(ma / peak));
                        float yMa = outer.yMax - Mathf.Max(1f, maRatio * (outer.height - 22f));
                        avgLine[i] = new Vector3(xCenter, yMa, 0f);
                    }
                }

                if (avgLine != null && avgLine.Length >= 2)
                {
                    Color prevHandles = Handles.color;
                    Handles.color = new Color(0.35f, 0.85f, 1f, 0.95f);
                    Handles.DrawAAPolyLine(2f, avgLine);
                    Handles.color = prevHandles;
                }
            }

            string targetLabel = "Total Frame";
            if (_selectedSampleId >= 0)
            {
                SampleRow sel = FindRowById(_selectedSampleId);
                targetLabel = sel != null ? sel.name : ("Sample " + _selectedSampleId);
            }

            Rect labelRect = new Rect(outer.x + 6f, outer.y + 3f, outer.width - 110f, 18f);
            string overlayInfo = string.Format(
                CultureInfo.InvariantCulture,
                "Timeline: {0}  |  Current: {1:F3} ms  |  Peak: {2:F3} ms  |  Cyan: 15-frame MA",
                targetLabel, latest, peak);
            GUI.Label(labelRect, overlayInfo, EditorStyles.whiteMiniLabel);

            if (_selectedSampleId >= 0)
            {
                Rect clearRect = new Rect(outer.xMax - 102f, outer.y + 2f, 96f, 16f);
                if (GUI.Button(clearRect, "Clear Selection", EditorStyles.miniButton))
                {
                    SetSelectedSample(-1);
                }
            }
        }

        private void DrawFlamegraphView()
        {
            Rect outer = GUILayoutUtility.GetRect(10f, 115f, GUILayout.ExpandWidth(true));
            outer.x += 4f;
            outer.width -= 8f;
            outer.y += 2f;
            outer.height -= 4f;

            EditorGUI.DrawRect(outer, new Color(0.11f, 0.12f, 0.15f, 1f));

            string hoverInfo = null;
            if (!_flamegraphEnabled)
            {
                GUI.Label(new Rect(outer.x + 8f, outer.y + 24f, outer.width - 16f, 20f),
                    "Flamegraph recording is disabled on UdonProfiler (enableFlamegraph = false).",
                    EditorStyles.whiteMiniLabel);
            }
            else if (_flameSpans.Count == 0)
            {
                GUI.Label(new Rect(outer.x + 8f, outer.y + 24f, outer.width - 16f, 20f),
                    EditorApplication.isPlaying
                        ? "No parent-child call spans captured in the last frame."
                        : "Enter Play Mode to capture per-frame call-stack Flamegraph spans.",
                    EditorStyles.whiteMiniLabel);
            }
            else
            {
                int maxDepth = 0;
                for (int i = 0; i < _flameSpans.Count; i++)
                {
                    if (_flameSpans[i].depth > maxDepth) maxDepth = _flameSpans[i].depth;
                }

                double totalSpan = _lastFlameSpanMs > 0.0001 ? _lastFlameSpanMs : 1.0;
                float topHeaderH = 20f;
                float plotH = outer.height - topHeaderH - 4f;
                int depthCount = maxDepth + 1;
                float rowH = Mathf.Clamp(plotH / Mathf.Max(1, depthCount), 14f, 24f);

                for (int i = 0; i < _flameSpans.Count; i++)
                {
                    FlameSpanEntry sp = _flameSpans[i];
                    float x = outer.x + 4f + (float)(sp.start_ms / totalSpan) * (outer.width - 8f);
                    float w = Mathf.Max(2f, (float)(sp.duration_ms / totalSpan) * (outer.width - 8f) - 1f);
                    float y = outer.y + topHeaderH + sp.depth * rowH;
                    if (y + rowH > outer.yMax) continue;

                    Rect bar = new Rect(x, y, w, rowH - 2f);
                    Color c = GetSampleColor(sp.sampleId);
                    if (sp.sampleId == _selectedSampleId)
                    {
                        EditorGUI.DrawRect(new Rect(bar.x - 1f, bar.y - 1f, bar.width + 2f, bar.height + 2f), Color.white);
                    }
                    EditorGUI.DrawRect(bar, c);

                    if (w > 42f)
                    {
                        GUI.Label(new Rect(bar.x + 3f, bar.y + 1f, bar.width - 6f, bar.height - 2f),
                            sp.sampleName + " (" + sp.duration_ms.ToString("F2", CultureInfo.InvariantCulture) + "ms)",
                            EditorStyles.whiteMiniLabel);
                    }

                    if (bar.Contains(Event.current.mousePosition))
                    {
                        double pctFrame = sp.duration_ms / totalSpan * 100.0;
                        hoverInfo = string.Format(
                            CultureInfo.InvariantCulture,
                            "{0}  |  Total: {1:F3} ms  |  Self: {2:F3} ms  |  +{3:F3} ms  ({4:F1}%)",
                            sp.sampleName, sp.duration_ms, sp.self_ms, sp.start_ms, pctFrame);

                        if (Event.current.type == EventType.MouseDown)
                        {
                            SetSelectedSample(sp.sampleId == _selectedSampleId ? -1 : sp.sampleId);
                            Event.current.Use();
                        }
                    }
                }
            }

            string hdr = hoverInfo ?? string.Format(
                CultureInfo.InvariantCulture,
                "Flamegraph (last frame): {0} span(s)  |  Total span: {1:F3} ms  |  Hover or click a bar",
                _flameSpans.Count, _lastFlameSpanMs);
            GUI.Label(new Rect(outer.x + 6f, outer.y + 3f, outer.width - 12f, 18f), hdr, EditorStyles.whiteMiniLabel);

            _flameTreeScrollPos = EditorGUILayout.BeginScrollView(_flameTreeScrollPos, GUILayout.Height(90f));
            for (int i = 0; i < _flameSpans.Count; i++)
            {
                FlameSpanEntry sp = _flameSpans[i];
                string indent = new string(' ', sp.depth * 4);
                string prefix = sp.depth > 0 ? "└─ " : "";
                EditorGUILayout.LabelField(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "{0}{1}{2}   Total: {3:F3} ms   Self: {4:F3} ms",
                        indent, prefix, sp.sampleName, sp.duration_ms, sp.self_ms),
                    EditorStyles.miniLabel);
            }
            EditorGUILayout.EndScrollView();
        }

        private void DrawBreakdownView()
        {
            Rect outer = GUILayoutUtility.GetRect(10f, 190f, GUILayout.ExpandWidth(true));
            outer.x += 4f;
            outer.width -= 8f;
            outer.y += 2f;
            outer.height -= 4f;

            EditorGUI.DrawRect(outer, new Color(0.11f, 0.12f, 0.15f, 1f));

            List<SampleRow> ranked = new List<SampleRow>(_filteredRows);
            ranked.Sort((a, b) => b.last_frame_ms.CompareTo(a.last_frame_ms));

            double totalFrame = 0.0;
            for (int i = 0; i < ranked.Count; i++) totalFrame += ranked[i].last_frame_ms;

            GUI.Label(new Rect(outer.x + 6f, outer.y + 3f, outer.width - 12f, 18f),
                string.Format(CultureInfo.InvariantCulture,
                    "Frame Breakdown ({0})  |  Profiled: {1:F3} ms  |  Target Budget: {2:F2} ms",
                    _groupByScript ? "by Script" : "by Method", totalFrame, _targetBudgetMs),
                EditorStyles.whiteMiniLabel);

            if (ranked.Count == 0 || totalFrame <= 0.00001)
            {
                GUI.Label(new Rect(outer.x + 8f, outer.y + 30f, outer.width - 16f, 20f),
                    "No frame timing samples available yet.", EditorStyles.whiteMiniLabel);
                return;
            }

            Rect stackedRect = new Rect(outer.x + 8f, outer.y + 24f, outer.width - 16f, 20f);
            EditorGUI.DrawRect(stackedRect, new Color(0.07f, 0.08f, 0.10f, 1f));
            float curX = stackedRect.x;
            for (int i = 0; i < ranked.Count; i++)
            {
                SampleRow r = ranked[i];
                float w = (float)(r.last_frame_ms / totalFrame) * stackedRect.width;
                if (w < 1f) continue;
                EditorGUI.DrawRect(new Rect(curX, stackedRect.y, w - 1f, stackedRect.height),
                    GetSampleColor(r.id >= 0 ? r.id : i));
                curX += w;
            }

            int maxRows = Mathf.Min(ranked.Count, 7);
            float y = outer.y + 52f;
            float rowH = 18f;
            float barAreaW = Mathf.Max(80f, (outer.width - 24f) * 0.45f);
            for (int i = 0; i < maxRows; i++)
            {
                SampleRow r = ranked[i];
                double pctFrame = r.last_frame_ms / totalFrame * 100.0;
                double pctBudget = _targetBudgetMs > 0.0 ? (r.last_frame_ms / _targetBudgetMs * 100.0) : 0.0;

                Rect nameRect = new Rect(outer.x + 8f, y, outer.width - barAreaW - 220f, rowH);
                GUI.Label(nameRect, r.name, EditorStyles.whiteMiniLabel);

                Rect barBg = new Rect(outer.xMax - barAreaW - 204f, y + 3f, barAreaW, rowH - 6f);
                EditorGUI.DrawRect(barBg, new Color(0.18f, 0.20f, 0.24f, 1f));
                float fillW = Mathf.Clamp01((float)(pctFrame / 100.0)) * barBg.width;
                EditorGUI.DrawRect(new Rect(barBg.x, barBg.y, fillW, barBg.height),
                    GetSampleColor(r.id >= 0 ? r.id : i));

                Rect statRect = new Rect(outer.xMax - 198f, y, 192f, rowH);
                GUI.Label(statRect,
                    string.Format(CultureInfo.InvariantCulture, "{0:F3}ms | {1:F1}% frm | {2:F1}% bgt",
                        r.last_frame_ms, pctFrame, pctBudget),
                    EditorStyles.whiteMiniLabel);

                y += rowH + 1f;
            }
        }

        private void DrawHistogramView()
        {
            Rect outer = GUILayoutUtility.GetRect(10f, 190f, GUILayout.ExpandWidth(true));
            outer.x += 4f;
            outer.width -= 8f;
            outer.y += 2f;
            outer.height -= 4f;

            EditorGUI.DrawRect(outer, new Color(0.11f, 0.12f, 0.15f, 1f));

            if (_historyCount == 0)
            {
                GUI.Label(new Rect(outer.x + 8f, outer.y + 24f, outer.width - 16f, 20f),
                    "Latency Histogram: waiting for frame history in Play Mode.", EditorStyles.whiteMiniLabel);
                return;
            }

            string[] bucketNames = { "<1ms", "1-2ms", "2-4ms", "4-8ms", "8-11.1", "11.1-13.9", ">13.9ms" };
            int[] counts = new int[7];
            double[] sorted = new double[_historyCount];

            for (int i = 0; i < _historyCount; i++)
            {
                double v = GetHistoryAt(i);
                sorted[i] = v;
                if (v < 1.0) counts[0]++;
                else if (v < 2.0) counts[1]++;
                else if (v < 4.0) counts[2]++;
                else if (v < 8.0) counts[3]++;
                else if (v < 11.11) counts[4]++;
                else if (v < 13.89) counts[5]++;
                else counts[6]++;
            }

            Array.Sort(sorted);
            double minMs = sorted[0];
            double maxMs = sorted[_historyCount - 1];
            double p50 = Percentile(sorted, 0.50);
            double p95 = Percentile(sorted, 0.95);
            double p99 = Percentile(sorted, 0.99);

            GUI.Label(new Rect(outer.x + 6f, outer.y + 3f, outer.width - 12f, 18f),
                string.Format(CultureInfo.InvariantCulture,
                    "Latency Distribution ({0} frames)  |  Min: {1:F2}  P50: {2:F2}  P95: {3:F2}  P99: {4:F2}  Max: {5:F2} ms",
                    _historyCount, minMs, p50, p95, p99, maxMs),
                EditorStyles.whiteMiniLabel);

            int maxBucket = 1;
            for (int i = 0; i < counts.Length; i++)
            {
                if (counts[i] > maxBucket) maxBucket = counts[i];
            }

            float plotTop = outer.y + 28f;
            float plotBottom = outer.yMax - 22f;
            float plotH = plotBottom - plotTop;
            float slotW = (outer.width - 24f) / counts.Length;

            for (int i = 0; i < counts.Length; i++)
            {
                float ratio = (float)counts[i] / maxBucket;
                float barH = counts[i] > 0 ? Mathf.Max(3f, ratio * (plotH - 16f)) : 1f;
                float bx = outer.x + 12f + i * slotW + slotW * 0.15f;
                float bw = slotW * 0.70f;
                Rect bar = new Rect(bx, plotBottom - barH, bw, barH);

                Color c = i <= 3
                    ? new Color(0.28f, 0.78f, 0.46f, 0.95f)
                    : (i <= 5 ? new Color(0.92f, 0.68f, 0.22f, 0.95f) : new Color(0.88f, 0.28f, 0.28f, 0.95f));
                EditorGUI.DrawRect(bar, c);

                GUI.Label(new Rect(bx, plotBottom - barH - 16f, bw, 16f),
                    counts[i].ToString(CultureInfo.InvariantCulture), EditorStyles.whiteMiniLabel);
                GUI.Label(new Rect(bx, plotBottom + 2f, bw + 12f, 16f),
                    bucketNames[i], EditorStyles.whiteMiniLabel);
            }
        }

        private void DrawHotspotsView()
        {
            Rect outer = GUILayoutUtility.GetRect(10f, 195f, GUILayout.ExpandWidth(true));
            outer.x += 4f;
            outer.width -= 8f;
            outer.y += 2f;
            outer.height -= 4f;

            EditorGUI.DrawRect(outer, new Color(0.11f, 0.12f, 0.15f, 1f));

            const float padLeft = 42f;
            const float padRight = 16f;
            const float padTop = 24f;
            const float padBottom = 22f;
            Rect plot = new Rect(
                outer.x + padLeft,
                outer.y + padTop,
                Mathf.Max(60f, outer.width - padLeft - padRight),
                Mathf.Max(60f, outer.height - padTop - padBottom));
            EditorGUI.DrawRect(plot, new Color(0.08f, 0.09f, 0.12f, 1f));

            EditorGUI.DrawRect(new Rect(plot.x + plot.width * 0.5f, plot.y, 1f, plot.height), new Color(1f, 1f, 1f, 0.14f));
            EditorGUI.DrawRect(new Rect(plot.x, plot.y + plot.height * 0.5f, plot.width, 1f), new Color(1f, 1f, 1f, 0.14f));

            Color mutedTint = GUI.contentColor;
            GUI.contentColor = new Color(0.62f, 0.66f, 0.72f, 0.85f);
            GUI.Label(new Rect(plot.x + 6f, plot.y + 3f, 140f, 16f), "Heavy Single-Call", EditorStyles.whiteMiniLabel);
            GUI.Label(new Rect(plot.xMax - 110f, plot.y + 3f, 104f, 16f), "Critical Hotspot", EditorStyles.whiteMiniLabel);
            GUI.Label(new Rect(plot.x + 6f, plot.yMax - 17f, 110f, 16f), "Low Impact", EditorStyles.whiteMiniLabel);
            GUI.Label(new Rect(plot.xMax - 104f, plot.yMax - 17f, 98f, 16f), "High Frequency", EditorStyles.whiteMiniLabel);
            GUI.contentColor = mutedTint;

            int maxCalls = 1;
            double maxAvg = 0.01;
            double maxFrame = 0.01;
            for (int i = 0; i < _filteredRows.Count; i++)
            {
                SampleRow r = _filteredRows[i];
                if (r.last_frame_calls > maxCalls) maxCalls = r.last_frame_calls;
                if (r.avg_ms > maxAvg) maxAvg = r.avg_ms;
                if (r.last_frame_ms > maxFrame) maxFrame = r.last_frame_ms;
            }

            double xAxisMax = Math.Max(maxCalls * 1.25, 4.0);
            double yAxisMax = Math.Max(maxAvg * 1.2, 0.5);

            GUI.Label(new Rect(outer.x + 4f, plot.y - 2f, padLeft - 6f, 16f),
                yAxisMax.ToString("F1", CultureInfo.InvariantCulture) + "ms", EditorStyles.whiteMiniLabel);
            GUI.Label(new Rect(outer.x + 4f, plot.y + plot.height * 0.5f - 8f, padLeft - 6f, 16f),
                (yAxisMax * 0.5).ToString("F1", CultureInfo.InvariantCulture), EditorStyles.whiteMiniLabel);
            GUI.Label(new Rect(outer.x + 4f, plot.yMax - 14f, padLeft - 6f, 16f),
                "0", EditorStyles.whiteMiniLabel);

            GUI.Label(new Rect(plot.x, plot.yMax + 2f, 40f, 16f), "0", EditorStyles.whiteMiniLabel);
            GUI.Label(new Rect(plot.x + plot.width * 0.5f - 10f, plot.yMax + 2f, 40f, 16f),
                (xAxisMax * 0.5).ToString("F0", CultureInfo.InvariantCulture), EditorStyles.whiteMiniLabel);
            GUI.Label(new Rect(plot.xMax - 64f, plot.yMax + 2f, 64f, 16f),
                xAxisMax.ToString("F0", CultureInfo.InvariantCulture) + " calls/f", EditorStyles.whiteMiniLabel);

            List<SampleRow> ranked = new List<SampleRow>(_filteredRows);
            ranked.Sort((a, b) => b.last_frame_ms.CompareTo(a.last_frame_ms));

            List<Rect> placedLabels = new List<Rect>(5);
            string hoverText = null;
            for (int i = 0; i < ranked.Count; i++)
            {
                SampleRow r = ranked[i];
                float nx = Mathf.Clamp01((float)(r.last_frame_calls / xAxisMax));
                float ny = Mathf.Clamp01((float)(r.avg_ms / yAxisMax));
                float px = plot.x + 10f + nx * (plot.width - 20f);
                float py = plot.yMax - 10f - ny * (plot.height - 20f);
                float size = Mathf.Lerp(7f, 15f, Mathf.Clamp01((float)(r.last_frame_ms / maxFrame)));

                Rect dot = new Rect(px - size * 0.5f, py - size * 0.5f, size, size);
                Color c = GetSampleColor(r.id >= 0 ? r.id : i);
                Color border = r.id == _selectedSampleId ? Color.white : new Color(0.04f, 0.05f, 0.07f, 0.95f);
                EditorGUI.DrawRect(new Rect(dot.x - 1f, dot.y - 1f, dot.width + 2f, dot.height + 2f), border);
                EditorGUI.DrawRect(dot, c);

                if (i < 5)
                {
                    int dotIdx = r.name.LastIndexOf('.');
                    string shortName = (dotIdx >= 0 && dotIdx + 1 < r.name.Length) ? r.name.Substring(dotIdx + 1) : r.name;
                    string lblText = shortName + " (" + r.avg_ms.ToString("F2", CultureInfo.InvariantCulture) + "ms)";
                    Vector2 textSize = EditorStyles.whiteMiniLabel.CalcSize(new GUIContent(lblText));
                    float lw = textSize.x + 4f;
                    float lh = 15f;

                    float lx = px + size * 0.5f + 5f;
                    if (lx + lw > plot.xMax - 4f)
                    {
                        lx = px - size * 0.5f - lw - 5f;
                    }
                    lx = Mathf.Clamp(lx, plot.x + 2f, Mathf.Max(plot.x + 2f, plot.xMax - lw - 2f));

                    float ly = Mathf.Clamp(py - 8f, plot.y + 2f, Mathf.Max(plot.y + 2f, plot.yMax - lh - 2f));
                    Rect lblRect = new Rect(lx, ly, lw, lh);
                    for (int tries = 0; tries < 4; tries++)
                    {
                        bool overlaps = false;
                        for (int p = 0; p < placedLabels.Count; p++)
                        {
                            if (lblRect.Overlaps(placedLabels[p]))
                            {
                                overlaps = true;
                                break;
                            }
                        }
                        if (!overlaps) break;
                        float step = (tries % 2 == 0 ? 1f : -1f) * (14f * ((tries / 2) + 1));
                        lblRect.y = Mathf.Clamp(ly + step, plot.y + 2f, Mathf.Max(plot.y + 2f, plot.yMax - lh - 2f));
                    }
                    placedLabels.Add(lblRect);
                    GUI.Label(lblRect, lblText, EditorStyles.whiteMiniLabel);
                }

                if (dot.Contains(Event.current.mousePosition))
                {
                    hoverText = string.Format(
                        CultureInfo.InvariantCulture,
                        "{0}  |  {1} calls/f  |  avg {2:F3} ms  |  frame {3:F3} ms",
                        r.name, r.last_frame_calls, r.avg_ms, r.last_frame_ms);
                    if (Event.current.type == EventType.MouseDown && r.id >= 0)
                    {
                        SetSelectedSample(r.id == _selectedSampleId ? -1 : r.id);
                        Event.current.Use();
                    }
                }
            }

            string header = hoverText ?? string.Format(
                CultureInfo.InvariantCulture,
                "Hotspots Scatter: X = calls/frame (max {0})  |  Y = avg ms/call (max {1:F3} ms)  |  Size = ms/frame",
                maxCalls, maxAvg);
            GUI.Label(new Rect(outer.x + 6f, outer.y + 3f, outer.width - 12f, 18f), header, EditorStyles.whiteMiniLabel);
        }

        private void DrawNetworkView()
        {
            Rect outer = GUILayoutUtility.GetRect(10f, 190f, GUILayout.ExpandWidth(true));
            outer.x += 4f;
            outer.width -= 8f;
            outer.y += 2f;
            outer.height -= 4f;

            EditorGUI.DrawRect(outer, new Color(0.11f, 0.12f, 0.15f, 1f));

            GUI.Label(new Rect(outer.x + 6f, outer.y + 3f, outer.width - 12f, 18f),
                string.Format(CultureInfo.InvariantCulture,
                    "Network Multi-Player Telemetry ({0} reporter(s))  |  Budget: {1:F2} ms",
                    _networkPlayers.Count, _targetBudgetMs),
                EditorStyles.whiteMiniLabel);

            if (_networkPlayers.Count == 0)
            {
                GUI.Label(new Rect(outer.x + 10f, outer.y + 32f, outer.width - 20f, 44f),
                    "No NetworkProfilerReporter found in scene.\n" +
                    "Use Tools > Udon Profiler > Create Network Reporter (or place NetworkProfilerReporter on a VRCPlayerObject) to compare PC vs Quest players.",
                    EditorStyles.whiteMiniLabel);
                return;
            }

            double maxMs = _targetBudgetMs;
            for (int i = 0; i < _networkPlayers.Count; i++)
            {
                if (_networkPlayers[i].frame_ms > maxMs) maxMs = _networkPlayers[i].frame_ms;
            }

            float y = outer.y + 26f;
            float rowH = 22f;
            float barW = Mathf.Max(80f, (outer.width - 24f) * 0.36f);
            for (int i = 0; i < _networkPlayers.Count; i++)
            {
                if (y + rowH > outer.yMax - 18f) break;
                NetworkPlayerEntry p = _networkPlayers[i];
                string badge = p.isQuest ? "[Quest]" : "[PC]";
                string displayName = string.IsNullOrEmpty(p.playerName) ? ("Player #" + p.playerId) : p.playerName;
                if (!p.syncEnabled) displayName += " (sync off)";

                GUI.Label(new Rect(outer.x + 8f, y, outer.width - barW - 260f, rowH),
                    badge + " " + displayName, EditorStyles.whiteMiniLabel);

                Rect barBg = new Rect(outer.xMax - barW - 246f, y + 4f, barW, rowH - 8f);
                EditorGUI.DrawRect(barBg, new Color(0.18f, 0.20f, 0.24f, 1f));
                float fillW = Mathf.Clamp01((float)(p.frame_ms / maxMs)) * barBg.width;
                Color barColor = p.frame_ms > _targetBudgetMs
                    ? new Color(0.88f, 0.28f, 0.28f, 0.95f)
                    : (p.frame_ms >= _targetBudgetMs * 0.5
                        ? new Color(0.92f, 0.68f, 0.22f, 0.95f)
                        : new Color(0.28f, 0.78f, 0.46f, 0.95f));
                EditorGUI.DrawRect(new Rect(barBg.x, barBg.y, fillW, barBg.height), barColor);

                string info = string.Format(
                    CultureInfo.InvariantCulture,
                    "{0:F2}ms | Top: {1} ({2:F2}ms) | Spk:{3}",
                    p.frame_ms, p.topMethodName, p.topMethod_ms, p.spikeCount);
                GUI.Label(new Rect(outer.xMax - 240f, y, 232f, rowH), info, EditorStyles.whiteMiniLabel);

                y += rowH + 2f;
            }

            GUI.Label(new Rect(outer.x + 8f, outer.yMax - 18f, outer.width - 16f, 16f),
                "Tip: Add NetworkProfilerReporter to a VRCPlayerObject for automatic per-player sync (opt-in Manual sync, ~28 bytes).",
                EditorStyles.whiteMiniLabel);
        }

        private static Color GetSampleColor(int sampleId)
        {
            float hue = Mathf.Abs(sampleId * 0.61803398875f) % 1f;
            return Color.HSVToRGB(hue, 0.58f, 0.85f);
        }

        private static double Percentile(double[] sorted, double p)
        {
            if (sorted == null || sorted.Length == 0) return 0.0;
            double idx = p * (sorted.Length - 1);
            int lo = (int)Math.Floor(idx);
            int hi = (int)Math.Ceiling(idx);
            if (lo == hi) return sorted[lo];
            double frac = idx - lo;
            return sorted[lo] * (1.0 - frac) + sorted[hi] * frac;
        }

        private static void DrawBudgetLine(Rect outer, double peak, double budgetMs, Color color)
        {
            if (budgetMs > peak) return;
            float y = outer.yMax - (float)((budgetMs / peak) * (outer.height - 20f));
            EditorGUI.DrawRect(new Rect(outer.x, y, outer.width, 1f), color);
        }

        private void DrawTableHeader()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);

            DrawSortHeader("Name", SortColumn.Name, true, 0f);
            DrawSortHeader("Calls", SortColumn.Calls, false, 70f);
            DrawSortHeader("Total (ms)", SortColumn.TotalMs, false, 85f);
            DrawSortHeader("Avg (ms)", SortColumn.AvgMs, false, 80f);
            DrawSortHeader("Max (ms)", SortColumn.MaxMs, false, 80f);
            DrawSortHeader("ms/frame", SortColumn.LastFrameMs, false, 82f);
            DrawSortHeader("% Budget", SortColumn.BudgetPercent, false, 68f);

            EditorGUILayout.EndHorizontal();
        }

        private void DrawSortHeader(string label, SortColumn col, bool expand, float width)
        {
            string title = label;
            if (_sortColumn == col)
            {
                title += _sortDescending ? " \u25bc" : " \u25b2";
            }

            bool clicked = expand
                ? GUILayout.Button(title, EditorStyles.toolbarButton, GUILayout.ExpandWidth(true))
                : GUILayout.Button(title, EditorStyles.toolbarButton, GUILayout.Width(width));

            if (clicked)
            {
                if (_sortColumn == col)
                {
                    _sortDescending = !_sortDescending;
                }
                else
                {
                    _sortColumn = col;
                    _sortDescending = col != SortColumn.Name;
                }
                SortFilteredRows();
            }
        }

        private void DrawTableRows()
        {
            _scrollPos = EditorGUILayout.BeginScrollView(_scrollPos);

            if (_targetProfiler == null && _rows.Count == 0)
            {
                EditorGUILayout.HelpBox(
                    "No UdonProfiler component selected or found in the active scene. Add UdonProfiler to a GameObject and enter Play Mode.",
                    MessageType.Info);
            }
            else if (_filteredRows.Count == 0)
            {
                EditorGUILayout.HelpBox(
                    EditorApplication.isPlaying
                        ? "Waiting for matching recorded samples..."
                        : "Enter Play Mode (ClientSim) to profile UdonSharp scripts.",
                    MessageType.None);
            }
            else
            {
                for (int i = 0; i < _filteredRows.Count; i++)
                {
                    SampleRow row = _filteredRows[i];
                    bool isSelected = row.id == _selectedSampleId;

                    Rect rowRect = EditorGUILayout.BeginHorizontal(GUILayout.Height(20f));
                    if (isSelected)
                    {
                        EditorGUI.DrawRect(rowRect, new Color(0.20f, 0.42f, 0.72f, 0.45f));
                    }
                    else if ((i & 1) == 1)
                    {
                        EditorGUI.DrawRect(rowRect, new Color(0f, 0f, 0f, 0.12f));
                    }

                    EditorGUILayout.LabelField(row.name, GUILayout.ExpandWidth(true));
                    EditorGUILayout.LabelField(row.calls.ToString(CultureInfo.InvariantCulture), GUILayout.Width(70f));
                    EditorGUILayout.LabelField(row.total_ms.ToString("F3", CultureInfo.InvariantCulture), GUILayout.Width(85f));
                    EditorGUILayout.LabelField(row.avg_ms.ToString("F3", CultureInfo.InvariantCulture), GUILayout.Width(80f));
                    EditorGUILayout.LabelField(row.max_ms.ToString("F3", CultureInfo.InvariantCulture), GUILayout.Width(80f));
                    EditorGUILayout.LabelField(row.last_frame_ms.ToString("F3", CultureInfo.InvariantCulture), GUILayout.Width(82f));

                    double pct = _targetBudgetMs > 0.0 ? (row.last_frame_ms / _targetBudgetMs * 100.0) : 0.0;
                    Color prevColor = GUI.contentColor;
                    if (pct >= 60.0) GUI.contentColor = new Color(1f, 0.42f, 0.42f);
                    else if (pct >= 25.0) GUI.contentColor = new Color(1f, 0.80f, 0.35f);
                    else GUI.contentColor = new Color(0.55f, 0.92f, 0.60f);
                    EditorGUILayout.LabelField(pct.ToString("F1", CultureInfo.InvariantCulture) + "%", GUILayout.Width(68f));
                    GUI.contentColor = prevColor;

                    EditorGUILayout.EndHorizontal();

                    if (Event.current.type == EventType.MouseDown && rowRect.Contains(Event.current.mousePosition))
                    {
                        if (row.id >= 0)
                        {
                            SetSelectedSample(isSelected ? -1 : row.id);
                        }
                        Event.current.Use();
                    }
                }
            }

            EditorGUILayout.EndScrollView();
        }

        private void DrawSpikesSection()
        {
            string header = string.Format(
                CultureInfo.InvariantCulture,
                "Spikes (>= {0:F1} ms): {1} total (showing last {2})",
                _spikeThresholdMs, _totalSpikesRecorded, _spikes.Count);

            _showSpikes = EditorGUILayout.Foldout(_showSpikes, header, true);
            if (!_showSpikes) return;

            _spikesScrollPos = EditorGUILayout.BeginScrollView(_spikesScrollPos, GUILayout.Height(92f));
            if (_spikes.Count == 0)
            {
                EditorGUILayout.LabelField("No spikes recorded above threshold.", EditorStyles.miniLabel);
            }
            else
            {
                for (int i = 0; i < _spikes.Count; i++)
                {
                    SpikeEntry s = _spikes[i];
                    EditorGUILayout.LabelField(
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "Frame #{0}  |  {1}  |  {2:F3} ms",
                            s.frame, s.sampleName, s.duration_ms),
                        EditorStyles.miniLabel);
                }
            }
            EditorGUILayout.EndScrollView();
        }

        private void SetSelectedSample(int sampleId)
        {
            if (_selectedSampleId == sampleId) return;
            _selectedSampleId = sampleId;
            _historyHead = 0;
            _historyCount = 0;
            Repaint();
        }

        private bool PollProfilerData()
        {
            if (_targetProfiler == null)
            {
                TryAutoFindProfiler();
                if (_targetProfiler == null) return false;
            }

            UdonBehaviour backing = GetBackingUdonBehaviour();
            if (backing == null) return false;

            if (!backing.TryGetProgramVariable("sampleCount", out int sampleCount)) return false;
            backing.TryGetProgramVariable("sampleNames", out string[] names);
            backing.TryGetProgramVariable("callCounts", out int[] calls);
            backing.TryGetProgramVariable("totalMs", out double[] totalMs);
            backing.TryGetProgramVariable("averageMs", out double[] avgMs);
            backing.TryGetProgramVariable("maxMs", out double[] maxMs);
            backing.TryGetProgramVariable("lastFrameMs", out double[] lastFrameMs);
            backing.TryGetProgramVariable("lastFrameCalls", out int[] lastFrameCalls);
            backing.TryGetProgramVariable("isPaused", out bool paused);
            backing.TryGetProgramVariable("totalFramesProfiled", out int frames);
            backing.TryGetProgramVariable("totalLastFrameMs", out double frameTotal);
            backing.TryGetProgramVariable("estimatedOverheadUs", out double overheadUs);
            backing.TryGetProgramVariable("spikeThresholdMs", out double spikeThresh);
            backing.TryGetProgramVariable("totalSpikesRecorded", out int totalSpikes);
            backing.TryGetProgramVariable("spikeSampleIds", out int[] spikeIds);
            backing.TryGetProgramVariable("spikeMs", out double[] spikeMsArr);
            backing.TryGetProgramVariable("spikeFrames", out int[] spikeFramesArr);
            backing.TryGetProgramVariable("spikeHead", out int spikeHead);
            backing.TryGetProgramVariable("spikeCount", out int spikeCount);
            backing.TryGetProgramVariable("enableFlamegraph", out bool flameEnabled);
            backing.TryGetProgramVariable("lastFlameCount", out int flameCount);
            backing.TryGetProgramVariable("lastFlameSpanMs", out double flameSpanMs);
            backing.TryGetProgramVariable("lastFlameSampleIds", out int[] flameIds);
            backing.TryGetProgramVariable("lastFlameStartMs", out double[] flameStarts);
            backing.TryGetProgramVariable("lastFlameDurationMs", out double[] flameDurs);
            backing.TryGetProgramVariable("lastFlameDepth", out int[] flameDepths);
            backing.TryGetProgramVariable("lastFlameParentIdx", out int[] flameParents);

            _isPaused = paused;
            _totalFramesProfiled = frames;
            _totalLastFrameMs = frameTotal;
            _estimatedOverheadUs = overheadUs;
            _spikeThresholdMs = spikeThresh;
            _totalSpikesRecorded = totalSpikes;
            _flamegraphEnabled = flameEnabled;
            _lastFlameSpanMs = flameSpanMs;

            if (names == null || calls == null || totalMs == null || avgMs == null || maxMs == null || lastFrameMs == null)
            {
                return false;
            }

            int count = Mathf.Min(sampleCount, names.Length);
            count = Mathf.Min(count, calls.Length);
            count = Mathf.Min(count, totalMs.Length);
            count = Mathf.Min(count, avgMs.Length);
            count = Mathf.Min(count, maxMs.Length);
            count = Mathf.Min(count, lastFrameMs.Length);

            _rows.Clear();
            double selectedFrameVal = 0.0;
            for (int i = 0; i < count; i++)
            {
                SampleRow row = new SampleRow
                {
                    id = i,
                    name = string.IsNullOrEmpty(names[i]) ? ("Sample " + i) : names[i],
                    calls = calls[i],
                    total_ms = totalMs[i],
                    avg_ms = avgMs[i],
                    max_ms = maxMs[i],
                    last_frame_ms = lastFrameMs[i],
                    last_frame_calls = lastFrameCalls != null && i < lastFrameCalls.Length ? lastFrameCalls[i] : 0
                };
                _rows.Add(row);

                if (i == _selectedSampleId)
                {
                    selectedFrameVal = row.last_frame_ms;
                }
            }

            if (frames != _lastRecordedFrame)
            {
                _lastRecordedFrame = frames;
                PushHistory(_selectedSampleId >= 0 ? selectedFrameVal : frameTotal);
            }

            _spikes.Clear();
            if (spikeIds != null && spikeMsArr != null && spikeFramesArr != null && spikeCount > 0)
            {
                int cap = Mathf.Min(spikeIds.Length, Mathf.Min(spikeMsArr.Length, spikeFramesArr.Length));
                int n = Mathf.Min(spikeCount, cap);
                for (int k = 0; k < n; k++)
                {
                    int idx = (spikeHead - 1 - k + cap) % cap;
                    int sid = spikeIds[idx];
                    string sname = (sid >= 0 && sid < names.Length && !string.IsNullOrEmpty(names[sid]))
                        ? names[sid]
                        : ("Sample " + sid);
                    _spikes.Add(new SpikeEntry
                    {
                        frame = spikeFramesArr[idx],
                        sampleId = sid,
                        sampleName = sname,
                        duration_ms = spikeMsArr[idx]
                    });
                }
            }

            RebuildFlameSpans(names, flameCount, flameIds, flameStarts, flameDurs, flameDepths, flameParents);
            PollNetworkReporters(names);
            RebuildFilteredRows();
            return true;
        }

        private void RebuildFlameSpans(
            string[] names,
            int flameCount,
            int[] flameIds,
            double[] flameStarts,
            double[] flameDurs,
            int[] flameDepths,
            int[] flameParents)
        {
            _flameSpans.Clear();
            if (!_flamegraphEnabled || flameCount <= 0 ||
                flameIds == null || flameStarts == null || flameDurs == null || flameDepths == null || flameParents == null)
            {
                return;
            }

            int n = Mathf.Min(flameCount, flameIds.Length);
            n = Mathf.Min(n, flameStarts.Length);
            n = Mathf.Min(n, flameDurs.Length);
            n = Mathf.Min(n, flameDepths.Length);
            n = Mathf.Min(n, flameParents.Length);

            double[] childSums = new double[n];
            for (int i = 0; i < n; i++)
            {
                int p = flameParents[i];
                if (p >= 0 && p < n)
                {
                    childSums[p] += flameDurs[i];
                }
            }

            for (int i = 0; i < n; i++)
            {
                int sid = flameIds[i];
                string sname = (sid >= 0 && sid < names.Length && !string.IsNullOrEmpty(names[sid]))
                    ? names[sid]
                    : ("Sample " + sid);
                double selfMs = flameDurs[i] - childSums[i];
                if (selfMs < 0.0) selfMs = 0.0;

                _flameSpans.Add(new FlameSpanEntry
                {
                    index = i,
                    sampleId = sid,
                    sampleName = sname,
                    start_ms = flameStarts[i],
                    duration_ms = flameDurs[i],
                    self_ms = selfMs,
                    depth = flameDepths[i],
                    parentIndex = flameParents[i]
                });
            }
        }

        private void PollNetworkReporters(string[] names)
        {
            _networkPlayers.Clear();
            NetworkProfilerReporter[] reporters = FindObjectsOfType<NetworkProfilerReporter>(true);
            for (int i = 0; i < reporters.Length; i++)
            {
                NetworkProfilerReporter rep = reporters[i];
                if (rep == null) continue;
                UdonBehaviour ub = UdonSharpEditorUtility.GetBackingUdonBehaviour(rep);
                if (ub == null) continue;

                ub.TryGetProgramVariable("hasData", out bool hasData);
                ub.TryGetProgramVariable("enableSync", out bool syncEnabled);
                ub.TryGetProgramVariable("syncedPlayerId", out int playerId);
                ub.TryGetProgramVariable("cachedPlayerName", out string playerName);
                ub.TryGetProgramVariable("syncedFrameMs", out float frameMs);
                ub.TryGetProgramVariable("syncedTopMethodMs", out float topMs);
                ub.TryGetProgramVariable("syncedTopSampleId", out int topId);
                ub.TryGetProgramVariable("syncedSpikeCount", out int spikeCount);
                ub.TryGetProgramVariable("syncedOverheadUs", out float overheadUs);
                ub.TryGetProgramVariable("syncedIsQuest", out bool isQuest);

                if (!hasData && playerId < 0) continue;

                string topName = (topId >= 0 && names != null && topId < names.Length && !string.IsNullOrEmpty(names[topId]))
                    ? names[topId]
                    : (topId >= 0 ? ("Sample " + topId) : "-");

                _networkPlayers.Add(new NetworkPlayerEntry
                {
                    playerId = playerId,
                    playerName = playerName,
                    isQuest = isQuest,
                    frame_ms = frameMs,
                    topSampleId = topId,
                    topMethodName = topName,
                    topMethod_ms = topMs,
                    spikeCount = spikeCount,
                    overhead_us = overheadUs,
                    syncEnabled = syncEnabled
                });
            }
        }

        private void RebuildFilteredRows()
        {
            _filteredRows.Clear();
            string filter = _searchFilter != null ? _searchFilter.Trim() : "";
            bool hasFilter = filter.Length > 0;

            if (_groupByScript)
            {
                Dictionary<string, SampleRow> groups = new Dictionary<string, SampleRow>(StringComparer.Ordinal);
                List<SampleRow> orderedGroups = new List<SampleRow>();

                for (int i = 0; i < _rows.Count; i++)
                {
                    SampleRow row = _rows[i];
                    if (_hideZeroCalls && row.calls <= 0) continue;

                    int dot = row.name.LastIndexOf('.');
                    string scriptName = dot > 0 ? row.name.Substring(0, dot) : row.name;
                    if (hasFilter && scriptName.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;

                    if (!groups.TryGetValue(scriptName, out SampleRow g))
                    {
                        g = new SampleRow
                        {
                            id = -1 - orderedGroups.Count,
                            name = scriptName
                        };
                        groups.Add(scriptName, g);
                        orderedGroups.Add(g);
                    }

                    g.calls += row.calls;
                    g.total_ms += row.total_ms;
                    if (row.max_ms > g.max_ms) g.max_ms = row.max_ms;
                    g.last_frame_ms += row.last_frame_ms;
                    g.last_frame_calls += row.last_frame_calls;
                }

                for (int i = 0; i < orderedGroups.Count; i++)
                {
                    SampleRow g = orderedGroups[i];
                    g.avg_ms = g.calls > 0 ? g.total_ms / g.calls : 0.0;
                    _filteredRows.Add(g);
                }
            }
            else
            {
                for (int i = 0; i < _rows.Count; i++)
                {
                    SampleRow row = _rows[i];
                    if (_hideZeroCalls && row.calls <= 0) continue;
                    if (hasFilter && row.name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    _filteredRows.Add(row);
                }
            }

            SortFilteredRows();
        }

        private void SortFilteredRows()
        {
            _filteredRows.Sort((a, b) =>
            {
                int cmp;
                switch (_sortColumn)
                {
                    case SortColumn.Name:
                        cmp = string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase);
                        break;
                    case SortColumn.Calls:
                        cmp = a.calls.CompareTo(b.calls);
                        break;
                    case SortColumn.TotalMs:
                        cmp = a.total_ms.CompareTo(b.total_ms);
                        break;
                    case SortColumn.AvgMs:
                        cmp = a.avg_ms.CompareTo(b.avg_ms);
                        break;
                    case SortColumn.MaxMs:
                        cmp = a.max_ms.CompareTo(b.max_ms);
                        break;
                    case SortColumn.BudgetPercent:
                    default:
                        cmp = a.last_frame_ms.CompareTo(b.last_frame_ms);
                        break;
                }

                if (cmp == 0) cmp = a.id.CompareTo(b.id);
                return _sortDescending ? -cmp : cmp;
            });
        }

        private void ExportCsv()
        {
            string path = EditorUtility.SaveFilePanel(
                "Export Udon Profiler CSV",
                Application.dataPath,
                "udon-profiler-capture.csv",
                "csv");
            if (string.IsNullOrEmpty(path)) return;

            List<SampleRow> rowsToExport = _filteredRows.Count > 0 ? _filteredRows : _rows;
            File.WriteAllText(path, BuildCsv(rowsToExport), new UTF8Encoding(false));
            Debug.Log("[UdonProfiler] Exported CSV (" + rowsToExport.Count + " rows) to: " + path);
        }

        private void ExportJson()
        {
            string path = EditorUtility.SaveFilePanel(
                "Export Udon Profiler JSON",
                Application.dataPath,
                "udon-profiler-capture.json",
                "json");
            if (string.IsNullOrEmpty(path)) return;

            List<SampleRow> rowsToExport = _filteredRows.Count > 0 ? _filteredRows : _rows;
            ExportPayload payload = new ExportPayload
            {
                capturedAtUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                unityVersion = Application.unityVersion,
                totalFramesProfiled = _totalFramesProfiled,
                totalLastFrameMs = _totalLastFrameMs,
                targetBudgetMs = _targetBudgetMs,
                estimatedOverheadUs = _estimatedOverheadUs,
                spikeThresholdMs = _spikeThresholdMs,
                totalSpikesRecorded = _totalSpikesRecorded,
                isPaused = _isPaused,
                samples = rowsToExport.ToArray(),
                spikes = _spikes.ToArray(),
                flamegraph = _flameSpans.ToArray(),
                networkPlayers = _networkPlayers.ToArray()
            };

            File.WriteAllText(path, BuildJson(payload), new UTF8Encoding(false));
            Debug.Log("[UdonProfiler] Exported JSON (" + rowsToExport.Count + " rows) to: " + path);
        }

        public static string BuildCsv(List<SampleRow> rows)
        {
            StringBuilder sb = new StringBuilder(512);
            sb.AppendLine("id,name,calls,total_ms,avg_ms,max_ms,last_frame_ms,last_frame_calls");
            if (rows == null) return sb.ToString();

            for (int i = 0; i < rows.Count; i++)
            {
                SampleRow r = rows[i];
                sb.Append(r.id.ToString(CultureInfo.InvariantCulture)).Append(',');
                sb.Append(EscapeCsv(r.name)).Append(',');
                sb.Append(r.calls.ToString(CultureInfo.InvariantCulture)).Append(',');
                sb.Append(r.total_ms.ToString("F6", CultureInfo.InvariantCulture)).Append(',');
                sb.Append(r.avg_ms.ToString("F6", CultureInfo.InvariantCulture)).Append(',');
                sb.Append(r.max_ms.ToString("F6", CultureInfo.InvariantCulture)).Append(',');
                sb.Append(r.last_frame_ms.ToString("F6", CultureInfo.InvariantCulture)).Append(',');
                sb.AppendLine(r.last_frame_calls.ToString(CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        public static string BuildJson(ExportPayload payload)
        {
            return JsonUtility.ToJson(payload, true);
        }

        private static string EscapeCsv(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            if (value.IndexOfAny(new[] { ',', '"', '\n', '\r' }) < 0) return value;
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }

        private void PushHistory(double value)
        {
            _history[_historyHead] = value;
            _historyHead = (_historyHead + 1) % HistoryCapacity;
            if (_historyCount < HistoryCapacity) _historyCount++;
        }

        private double GetHistoryAt(int index)
        {
            int start = (_historyHead - _historyCount + HistoryCapacity) % HistoryCapacity;
            return _history[(start + index) % HistoryCapacity];
        }

        private SampleRow FindRowById(int id)
        {
            for (int i = 0; i < _rows.Count; i++)
            {
                if (_rows[i].id == id) return _rows[i];
            }
            return null;
        }

        private void ClearLocalSnapshot()
        {
            _rows.Clear();
            _filteredRows.Clear();
            _spikes.Clear();
            _flameSpans.Clear();
            _networkPlayers.Clear();
            _historyHead = 0;
            _historyCount = 0;
            _lastRecordedFrame = -1;
            _totalFramesProfiled = 0;
            _totalLastFrameMs = 0.0;
            _estimatedOverheadUs = 0.0;
            _totalSpikesRecorded = 0;
            _lastFlameSpanMs = 0.0;
        }

        private void TryAutoFindProfiler()
        {
            if (_targetProfiler == null)
            {
                _targetProfiler = FindObjectOfType<UdonProfiler>();
            }
        }

        private UdonBehaviour GetBackingUdonBehaviour()
        {
            return _targetProfiler != null
                ? UdonSharpEditorUtility.GetBackingUdonBehaviour(_targetProfiler)
                : null;
        }
    }
}
