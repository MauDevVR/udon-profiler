using System.Text;
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;

namespace MauDevVR.UdonProfiler
{
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class ProfilerOverlay : UdonSharpBehaviour
    {
        private const int TopCount = 10;

        public UdonProfiler profiler;
        public float refreshInterval = 0.5f;
        public double targetFrameBudgetMs = 11.11;
        public int maxNameLength = 30;
        public Text headerText;
        public Text bodyText;
        public Text pauseButtonLabel;

        private int[] _topIds;
        private double[] _topPrimary;
        private double[] _topSecondary;
        private StringBuilder _sb;
        private float _timer;
        private bool _initialized;

        private void Start()
        {
            EnsureInitialized();
            RefreshDisplay();
        }

        private void Update()
        {
            float interval = refreshInterval > 0.05f ? refreshInterval : 0.5f;
            _timer += Time.unscaledDeltaTime;
            if (_timer < interval) return;

            _timer = 0f;
            RefreshDisplay();
        }

        public void EnsureInitialized()
        {
            if (_initialized) return;

            _topIds = new int[TopCount];
            _topPrimary = new double[TopCount];
            _topSecondary = new double[TopCount];
            _sb = new StringBuilder(1024);

            if (headerText != null)
            {
                headerText.horizontalOverflow = HorizontalWrapMode.Wrap;
                headerText.resizeTextForBestFit = true;
                headerText.resizeTextMinSize = 14;
                headerText.resizeTextMaxSize = 22;
            }
            if (bodyText != null)
            {
                bodyText.horizontalOverflow = HorizontalWrapMode.Wrap;
                bodyText.verticalOverflow = VerticalWrapMode.Truncate;
                if (bodyText.fontSize > 17) bodyText.fontSize = 17;
            }

            _initialized = true;
        }

        public void RefreshDisplay()
        {
            EnsureInitialized();

            if (profiler == null)
            {
                if (headerText != null) headerText.text = "Udon Profiler  [NO PROFILER]";
                if (bodyText != null) bodyText.text = "Udon Profiler: no UdonProfiler assigned.";
                UpdatePauseLabel();
                return;
            }

            profiler.EnsureInitialized();

            double budget = targetFrameBudgetMs > 0.1 ? targetFrameBudgetMs : 11.11;
            string totalPct = (profiler.totalLastFrameMs / budget * 100.0).ToString("F1");

            if (headerText != null)
            {
                headerText.text = "Udon Profiler ["
                    + (profiler.isPaused ? "PAUSE" : "RUN")
                    + "] "
                    + profiler.totalLastFrameMs.ToString("F2")
                    + "ms ("
                    + totalPct
                    + "%) | ~"
                    + profiler.estimatedOverheadUs.ToString("F1")
                    + "us | Spk:"
                    + profiler.totalSpikesRecorded;
            }

            int found = SelectTopSamples();

            if (bodyText != null)
            {
                if (found == 0)
                {
                    bodyText.text = "No samples recorded yet.";
                }
                else
                {
                    string[] names = profiler.sampleNames;
                    double[] frameMs = profiler.lastFrameMs;
                    double[] avgMs = profiler.averageMs;
                    double[] maxMs = profiler.maxMs;
                    int[] calls = profiler.callCounts;
                    int maxLen = maxNameLength >= 10 ? maxNameLength : 30;

                    _sb.Length = 0;
                    for (int r = 0; r < found; r++)
                    {
                        int id = _topIds[r];
                        string sampleName = names[id];
                        if (sampleName.Length > maxLen)
                        {
                            sampleName = ".." + sampleName.Substring(sampleName.Length - (maxLen - 2));
                        }
                        double pct = frameMs[id] / budget * 100.0;
                        _sb.Append("#");
                        _sb.Append(r + 1);
                        _sb.Append("  ");
                        _sb.Append(sampleName);
                        _sb.Append(" | ");
                        _sb.Append(frameMs[id].ToString("F3"));
                        _sb.Append("ms (");
                        _sb.Append(pct.ToString("F1"));
                        _sb.Append("%) | avg ");
                        _sb.Append(avgMs[id].ToString("F2"));
                        _sb.Append(" | max ");
                        _sb.Append(maxMs[id].ToString("F2"));
                        _sb.Append(" | ");
                        _sb.Append(calls[id]);
                        _sb.Append("\n");
                    }

                    bodyText.text = _sb.ToString();
                }
            }

            UpdatePauseLabel();
        }

        public void OnPauseClicked()
        {
            if (profiler == null) return;
            profiler.TogglePause();
            RefreshDisplay();
        }

        public void OnResetClicked()
        {
            if (profiler == null) return;
            profiler.ResetStats();
            RefreshDisplay();
        }

        private int SelectTopSamples()
        {
            int count = profiler.sampleCount;
            int[] calls = profiler.callCounts;
            double[] primary = profiler.lastFrameMs;
            double[] secondary = profiler.averageMs;

            int found = 0;
            for (int i = 0; i < count; i++)
            {
                if (calls[i] <= 0) continue;

                double p = primary[i];
                double s = secondary[i];

                if (found == TopCount)
                {
                    double lastP = _topPrimary[TopCount - 1];
                    double lastS = _topSecondary[TopCount - 1];
                    if (p < lastP || (p == lastP && s <= lastS)) continue;
                }

                int insertAt = found < TopCount ? found : TopCount - 1;
                while (insertAt > 0)
                {
                    double prevP = _topPrimary[insertAt - 1];
                    double prevS = _topSecondary[insertAt - 1];
                    if (p < prevP || (p == prevP && s <= prevS)) break;

                    _topIds[insertAt] = _topIds[insertAt - 1];
                    _topPrimary[insertAt] = prevP;
                    _topSecondary[insertAt] = prevS;
                    insertAt--;
                }

                _topIds[insertAt] = i;
                _topPrimary[insertAt] = p;
                _topSecondary[insertAt] = s;
                if (found < TopCount) found++;
            }

            return found;
        }

        private void UpdatePauseLabel()
        {
            if (pauseButtonLabel == null) return;
            if (profiler != null && profiler.isPaused)
            {
                pauseButtonLabel.text = "Resume";
            }
            else
            {
                pauseButtonLabel.text = "Pause";
            }
        }
    }
}
