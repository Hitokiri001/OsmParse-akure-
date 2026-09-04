// LoadingScreenController.cs
// Minimal fullscreen loading screen. Shows a solid overlay immediately on
// Awake, polls VegetationLoader.IsWorldReady every frame, then fades out
// and disables itself once ready.
//
// Built entirely at runtime — no prefab, scene UI, or Canvas setup required.
// Drop this on any GameObject in the scene (WorldStreamer's GameObject is a
// reasonable default) and assign VegetationLoader in the Inspector.
//
// This is intentionally single-purpose: it only knows about
// VegetationLoader.IsWorldReady. If terrain/road readiness ever needs to
// gate the reveal too, add a small IReadinessGate-style check here rather
// than growing this class — keeps it easy to reason about.

using System.Collections;
using UnityEngine;
using UnityEngine.UI;

public class LoadingScreenController : MonoBehaviour
{
    [Header("Wiring")]
    public VegetationLoader VegetationLoader;

    [Header("Appearance")]
    public Color ScreenColor  = Color.black;
    public float FadeDuration = 0.4f;

    [Header("Safety")]
    [Tooltip("Hides the screen after this many seconds even if VegetationLoader " +
             "never reports ready, so a bug elsewhere can't soft-lock the player " +
             "behind a permanent black screen.")]
    public float MaxWaitSeconds = 30f;

    Canvas _canvas;
    Image  _panel;

    void Awake()
    {
        BuildUI();
    }

    void Start()
    {
        StartCoroutine(WaitAndFade());
    }

    // ── UI construction ───────────────────────────────────────────────────

    void BuildUI()
    {
        var canvasGO = new GameObject("LoadingScreenCanvas");
        canvasGO.transform.SetParent(transform, false);

        _canvas = canvasGO.AddComponent<Canvas>();
        _canvas.renderMode   = RenderMode.ScreenSpaceOverlay;
        _canvas.sortingOrder = 1000; // stays on top of everything else

        var scaler = canvasGO.AddComponent<CanvasScaler>();
        scaler.uiScaleMode         = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1080, 1920);

        canvasGO.AddComponent<GraphicRaycaster>();

        var panelGO = new GameObject("Panel");
        panelGO.transform.SetParent(canvasGO.transform, false);

        _panel = panelGO.AddComponent<Image>();
        _panel.color = ScreenColor;

        var rect = _panel.rectTransform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    // ── Wait + fade ──────────────────────────────────────────────────────

    IEnumerator WaitAndFade()
    {
        float elapsed = 0f;
        while (elapsed < MaxWaitSeconds)
        {
            if (VegetationLoader != null && VegetationLoader.IsWorldReady)
                break;
            elapsed += Time.deltaTime;
            yield return null;
        }

        float t    = 0f;
        Color from = _panel.color;
        Color to   = new Color(from.r, from.g, from.b, 0f);

        while (t < FadeDuration)
        {
            t += Time.deltaTime;
            _panel.color = Color.Lerp(from, to, t / FadeDuration);
            yield return null;
        }

        _canvas.gameObject.SetActive(false);
    }
}
