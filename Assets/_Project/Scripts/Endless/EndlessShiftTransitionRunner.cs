using System;
using System.Collections;
using UnityEngine;

namespace Crystalforge.Gameplay.Endless
{
    /// <summary>
    /// Lightweight brief freeze / loading overlay runner for Endless Mode from-scratch PCG map shifts.
    /// Flow: Show overlay -> pause simulation (Time.timeScale = 0) -> yield 1 frame -> run from-scratch rebuild ->
    /// settle 2 frames + Physics.SyncTransforms() -> hide overlay -> restore Time.timeScale & resume waves cleanly.
    /// </summary>
    public class EndlessShiftTransitionRunner : MonoBehaviour
    {
        public static EndlessShiftTransitionRunner Instance { get; private set; }

        private bool isTransitionActive;
        private string overlayTitle = "SHIFTING ARENA...";
        private string overlaySubtitle = "Generating Next PCG Biome & Branch Layout";
        private float progressFraction;
        private int totalTransitionsCompleted;

        private Texture2D dimBgTex;
        private Texture2D cardBgTex;
        private Texture2D borderTex;
        private Texture2D barBgTex;
        private Texture2D barFillTex;
        private GUIStyle titleStyle;
        private GUIStyle subStyle;

        public bool IsTransitionActive => isTransitionActive;
        public int TotalTransitionsCompleted => totalTransitionsCompleted;
        public string OverlayTitle => overlayTitle;
        public string OverlaySubtitle => overlaySubtitle;

        public static EndlessShiftTransitionRunner GetOrCreate()
        {
            if (Instance != null) return Instance;
            var existing = FindAnyObjectByType<EndlessShiftTransitionRunner>();
            if (existing != null) { Instance = existing; return existing; }
            var go = new GameObject("[EndlessShiftOverlay]");
            Instance = go.AddComponent<EndlessShiftTransitionRunner>();
            DontDestroyOnLoad(go);
            return Instance;
        }

        private void Awake()
        {
            if (Instance == null) Instance = this;
            else if (Instance != this) { Destroy(gameObject); return; }
        }

        public void RunShiftWithOverlay(
            string title,
            string subtitle,
            Action rebuildAction,
            Action onCompleted = null)
        {
            StartCoroutine(ShiftRoutine(title, subtitle, rebuildAction, onCompleted));
        }

        private IEnumerator ShiftRoutine(
            string title,
            string subtitle,
            Action rebuildAction,
            Action onCompleted)
        {
            if (isTransitionActive) yield break;

            isTransitionActive = true;
            overlayTitle = string.IsNullOrEmpty(title) ? "GENERATING NEXT ARENA..." : title;
            overlaySubtitle = string.IsNullOrEmpty(subtitle) ? "Rebuilding PCG Paths, Pedestals & Biome..." : subtitle;
            progressFraction = 0.25f;

            float previousTimeScale = Time.timeScale > 0.01f ? Time.timeScale : 1f;
            Time.timeScale = 0f;

            // Yield 1 frame so the loading/freeze overlay renders cleanly before teardown
            yield return null;

            progressFraction = 0.60f;
            try
            {
                rebuildAction?.Invoke();
            }
            catch (Exception ex)
            {
                Debug.LogError($"[EndlessShiftTransitionRunner] Exception during PCG arena rebuild: {ex}");
            }

            // Settle 2 frames so newly created road meshes, colliders, and pedestals stabilize cleanly
            progressFraction = 0.90f;
            Physics.SyncTransforms();
            yield return null;
            yield return null;

            progressFraction = 1.0f;
            isTransitionActive = false;
            totalTransitionsCompleted++;
            Time.timeScale = previousTimeScale;

            onCompleted?.Invoke();
        }

        private static Texture2D MakeTex(Color c)
        {
            var t = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            t.SetPixel(0, 0, c);
            t.Apply();
            t.hideFlags = HideFlags.HideAndDontSave;
            return t;
        }

        private void EnsureStyles()
        {
            if (dimBgTex == null) dimBgTex = MakeTex(new Color(0.03f, 0.05f, 0.09f, 0.92f));
            if (cardBgTex == null) cardBgTex = MakeTex(new Color(0.07f, 0.11f, 0.18f, 1.00f));
            if (borderTex == null) borderTex = MakeTex(new Color(0.28f, 0.84f, 0.98f, 1.00f));
            if (barBgTex == null) barBgTex = MakeTex(new Color(0.14f, 0.20f, 0.28f, 1.00f));
            if (barFillTex == null) barFillTex = MakeTex(new Color(0.25f, 0.90f, 0.98f, 1.00f));
            if (titleStyle != null) return;

            titleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 24,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = new Color(0.50f, 0.96f, 1.00f, 1f) }
            };
            subStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 15,
                alignment = TextAnchor.MiddleCenter,
                wordWrap = true,
                normal = { textColor = new Color(0.92f, 0.96f, 1.00f, 1f) }
            };
        }

        private void OnGUI()
        {
            if (!isTransitionActive) return;
            EnsureStyles();

            GUI.depth = -1000;
            GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), dimBgTex);

            float cw = 480f;
            float ch = 160f;
            Rect card = new Rect((Screen.width - cw) * 0.5f, (Screen.height - ch) * 0.5f, cw, ch);
            GUI.DrawTexture(new Rect(card.x - 3f, card.y - 3f, card.width + 6f, card.height + 6f), borderTex);
            GUI.DrawTexture(card, cardBgTex);

            GUI.Label(new Rect(card.x + 16f, card.y + 22f, card.width - 32f, 36f), overlayTitle, titleStyle);
            GUI.Label(new Rect(card.x + 16f, card.y + 62f, card.width - 32f, 32f), overlaySubtitle, subStyle);

            Rect bar = new Rect(card.x + 44f, card.y + 114f, card.width - 88f, 16f);
            GUI.DrawTexture(bar, barBgTex);
            GUI.DrawTexture(new Rect(bar.x, bar.y, bar.width * Mathf.Clamp01(progressFraction), bar.height), barFillTex);
        }
    }
}
