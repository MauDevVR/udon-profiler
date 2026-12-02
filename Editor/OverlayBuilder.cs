using UdonSharp;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.Events;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Components;
using VRC.Udon;

namespace MauDevVR.UdonProfiler.Editor
{
    public static class OverlayBuilder
    {
        private const string OverlayObjectName = "UdonProfiler_WorldOverlay";
        private const string NetworkReporterObjectName = "UdonProfiler_NetworkReporter";

        [MenuItem("Tools/Udon Profiler/Create Network Reporter", priority = 21)]
        public static void CreateNetworkReporter()
        {
            if (UdonSharpProgramAsset.GetProgramAssetForClass(typeof(NetworkProfilerReporter)) == null)
            {
                Debug.LogError("[UdonProfiler] NetworkProfilerReporter U# program asset is not ready yet. Focus Unity to finish compiling and retry.");
                return;
            }

            GameObject existing = GameObject.Find(NetworkReporterObjectName);
            if (existing != null)
            {
                Debug.Log("[UdonProfiler] '" + NetworkReporterObjectName + "' already exists in scene; selecting it without overwriting.");
                Selection.activeGameObject = existing;
                return;
            }

            GameObject go = new GameObject(NetworkReporterObjectName);
            Undo.RegisterCreatedObjectUndo(go, "Create Udon Profiler Network Reporter");

            NetworkProfilerReporter reporter = go.AddUdonSharpComponent<NetworkProfilerReporter>();
            reporter.profiler = Object.FindObjectOfType<UdonProfiler>();
            reporter.enableSync = true;
            UdonSharpEditorUtility.CopyProxyToUdon(reporter);
            EditorUtility.SetDirty(go);
            Selection.activeGameObject = go;
        }

        [MenuItem("Tools/Udon Profiler/Create World Overlay", priority = 20)]
        public static void CreateWorldOverlay()
        {
            if (UdonSharpProgramAsset.GetProgramAssetForClass(typeof(ProfilerOverlay)) == null)
            {
                Debug.LogError("[UdonProfiler] ProfilerOverlay U# program asset is not ready yet. Focus Unity to finish compiling and retry.");
                return;
            }

            GameObject existing = GameObject.Find(OverlayObjectName);
            if (existing != null)
            {
                Debug.Log("[UdonProfiler] '" + OverlayObjectName + "' already exists in scene; selecting it without overwriting.");
                Selection.activeGameObject = existing;
                return;
            }

            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            GameObject root = new GameObject(OverlayObjectName);
            Undo.RegisterCreatedObjectUndo(root, "Create Udon Profiler World Overlay");

            RectTransform rootRect = root.AddComponent<RectTransform>();
            rootRect.sizeDelta = new Vector2(1080f, 520f);
            rootRect.localScale = Vector3.one * 0.0018f;
            rootRect.position = new Vector3(0f, 1.6f, 2.5f);
            rootRect.rotation = Quaternion.identity;

            Canvas canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;

            CanvasScaler scaler = root.AddComponent<CanvasScaler>();
            scaler.dynamicPixelsPerUnit = 10f;

            root.AddComponent<GraphicRaycaster>();
            root.AddComponent<VRCUiShape>();

            Image bg = root.AddComponent<Image>();
            bg.color = new Color(0.08f, 0.09f, 0.12f, 0.92f);

            Text headerText = CreateText(root.transform, "HeaderText", font, 20, FontStyle.Bold,
                new Color(0.95f, 0.96f, 0.98f, 1f), TextAnchor.MiddleLeft,
                new Vector2(24f, -14f), new Vector2(-280f, 48f),
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f));
            headerText.resizeTextForBestFit = true;
            headerText.resizeTextMinSize = 14;
            headerText.resizeTextMaxSize = 22;
            headerText.text = "Udon Profiler";

            Text pauseLabel;
            Button pauseButton = CreateButton(root.transform, "PauseButton", "Pause", font,
                new Color(0.20f, 0.45f, 0.78f, 1f),
                new Vector2(-148f, -16f), new Vector2(114f, 42f), out pauseLabel);

            Text resetLabel;
            Button resetButton = CreateButton(root.transform, "ResetButton", "Reset", font,
                new Color(0.68f, 0.25f, 0.25f, 1f),
                new Vector2(-24f, -16f), new Vector2(114f, 42f), out resetLabel);

            Text bodyText = CreateText(root.transform, "BodyText", font, 17, FontStyle.Normal,
                new Color(0.86f, 0.90f, 0.94f, 1f), TextAnchor.UpperLeft,
                new Vector2(24f, -76f), new Vector2(-48f, -100f),
                new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0.5f, 0.5f));
            RectTransform bodyRect = bodyText.rectTransform;
            bodyRect.offsetMin = new Vector2(24f, 24f);
            bodyRect.offsetMax = new Vector2(-24f, -76f);
            bodyText.horizontalOverflow = HorizontalWrapMode.Wrap;
            bodyText.verticalOverflow = VerticalWrapMode.Truncate;
            bodyText.lineSpacing = 1.25f;
            bodyText.text = "Waiting for Play Mode...";

            ProfilerOverlay overlay = root.AddUdonSharpComponent<ProfilerOverlay>();
            overlay.profiler = Object.FindObjectOfType<UdonProfiler>();
            overlay.headerText = headerText;
            overlay.bodyText = bodyText;
            overlay.pauseButtonLabel = pauseLabel;

            UdonBehaviour backingUdon = UdonSharpEditorUtility.GetBackingUdonBehaviour(overlay);
            if (backingUdon != null)
            {
                UnityEventTools.AddStringPersistentListener(pauseButton.onClick, backingUdon.SendCustomEvent, "OnPauseClicked");
                UnityEventTools.AddStringPersistentListener(resetButton.onClick, backingUdon.SendCustomEvent, "OnResetClicked");
            }

            UdonSharpEditorUtility.CopyProxyToUdon(overlay);
            EditorUtility.SetDirty(root);
            Selection.activeGameObject = root;
        }

        private static Text CreateText(
            Transform parent,
            string name,
            Font font,
            int fontSize,
            FontStyle style,
            Color color,
            TextAnchor alignment,
            Vector2 anchoredPos,
            Vector2 sizeDelta,
            Vector2 anchorMin,
            Vector2 anchorMax,
            Vector2 pivot)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);

            RectTransform rect = go.AddComponent<RectTransform>();
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.pivot = pivot;
            rect.anchoredPosition = anchoredPos;
            rect.sizeDelta = sizeDelta;

            Text text = go.AddComponent<Text>();
            text.font = font;
            text.fontSize = fontSize;
            text.fontStyle = style;
            text.color = color;
            text.alignment = alignment;
            text.raycastTarget = false;
            return text;
        }

        private static Button CreateButton(
            Transform parent,
            string name,
            string label,
            Font font,
            Color bgColor,
            Vector2 anchoredPos,
            Vector2 sizeDelta,
            out Text labelText)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);

            RectTransform rect = go.AddComponent<RectTransform>();
            rect.anchorMin = new Vector2(1f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(1f, 1f);
            rect.anchoredPosition = anchoredPos;
            rect.sizeDelta = sizeDelta;

            Image img = go.AddComponent<Image>();
            img.color = bgColor;

            Button button = go.AddComponent<Button>();
            button.targetGraphic = img;

            labelText = CreateText(go.transform, "Label", font, 20, FontStyle.Bold,
                Color.white, TextAnchor.MiddleCenter,
                Vector2.zero, Vector2.zero,
                Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f));
            labelText.text = label;

            return button;
        }
    }
}
