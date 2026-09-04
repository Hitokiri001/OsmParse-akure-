// TouchLookZone.cs
// Touch-drag-to-look zone covering the right half of the screen. Builds its
// own Canvas + invisible Image entirely at runtime — no manual UI/prefab
// setup required, just drop this component on any GameObject in the scene.
//
// Not part of the generated Input Actions asset: a screen-region-gated drag
// isn't representable as a declarative Input System binding (bindings match
// a control, not "a control while touch started past x=960"), so this reads
// pointer events directly via Unity UI's event interfaces instead.
// MobileInputReader sums this with the Player/Look action every frame, so
// gameplay code never needs to know which source supplied the look input.
//
// Requires an EventSystem in the scene with an Input System UI Input Module
// (not the legacy Standalone Input Module) for pointer events to fire at
// all — if look input does nothing, check that first.
 
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
 
public class TouchLookZone : MonoBehaviour
{
    [Header("Sensitivity")]
    [Tooltip("Multiplies raw screen-pixel drag delta before it's exposed via " +
             "ConsumeDelta(). Screen-pixel deltas are large numbers — start low " +
             "and raise it while tuning against your Cinemachine input axis gain.")]
    public float Sensitivity = 0.15f;
 
    Vector2 _accumulatedDelta;
    Vector2 _lastPointerPos;
    bool    _dragging;
 
    void Awake()
    {
        BuildZone();
    }
 
    // ── Runtime UI construction ─────────────────────────────────────────
 
    void BuildZone()
    {
        // Deliberately a brand-new, unparented GameObject rather than adding
        // Canvas/Image directly to this component's own host GameObject.
        // If something else UI-related also lives on that host (e.g.
        // MobileTouchUI, if you put all the input scripts on one
        // GameObject — which is fine to do), adding a Canvas there risks
        // nesting one Canvas inside another the moment anything else parents
        // UI under the same transform. Unity doesn't support nested
        // Canvases properly ("Non-root Canvases will not be scaled" +
        // broken layout/raycasting) — a fully independent root avoids that
        // regardless of what else shares this component's GameObject.
        var zoneGO = new GameObject("TouchLookZoneUI");
 
        var canvas = zoneGO.AddComponent<Canvas>();
        canvas.renderMode   = RenderMode.ScreenSpaceOverlay;
        // Deliberately LOW — must stay below whatever sortingOrder your
        // button/UI canvas uses (Unity's default for a new Canvas is 0).
        // This panel covers the entire right half of the screen; if it sits
        // ABOVE a button canvas, it silently swallows every click meant for
        // any button placed in that region, since the UI raycaster always
        // gives priority to the higher-sortingOrder canvas for overlapping
        // screen space. If you deliberately raise your button canvas's sort
        // order higher than this, raise this to match; just keep it lower.
        canvas.sortingOrder = -100;
 
        var scaler = zoneGO.AddComponent<CanvasScaler>();
        scaler.uiScaleMode         = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080); // landscape — see MobileTouchUI.cs
 
        zoneGO.AddComponent<GraphicRaycaster>();
 
        // Fully transparent but still raycast-targetable — alpha 0 only
        // affects visibility, not whether it can be hit by the raycaster.
        var image = zoneGO.AddComponent<Image>();
        image.color         = new Color(0f, 0f, 0f, 0f);
        image.raycastTarget = true;
 
        var rect = image.rectTransform;
        // Right half of the screen, full height.
        rect.anchorMin = new Vector2(0.5f, 0f);
        rect.anchorMax = new Vector2(1f, 1f);
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
 
        // Pointer events only fire on the exact GameObject that was hit, so
        // the handler has to live on zoneGO, not on this component's own
        // (different) GameObject — this small forwarder relays to us.
        var forwarder = zoneGO.AddComponent<TouchLookZoneForwarder>();
        forwarder.Owner = this;
    }
 
    // ── Drag handling (invoked via TouchLookZoneForwarder) ──────────────
 
    public void HandlePointerDown(PointerEventData eventData)
    {
        _dragging       = true;
        _lastPointerPos = eventData.position;
    }
 
    public void HandleDrag(PointerEventData eventData)
    {
        if (!_dragging) return;
 
        Vector2 delta = eventData.position - _lastPointerPos;
        _lastPointerPos = eventData.position;
        _accumulatedDelta += delta * Sensitivity;
    }
 
    public void HandlePointerUp(PointerEventData eventData)
    {
        _dragging = false;
    }
 
    /// Returns and clears the accumulated look delta since the last call.
    /// MobileInputReader calls this once per frame — don't call it elsewhere
    /// too, or each caller only gets part of the drag.
    public Vector2 ConsumeDelta()
    {
        Vector2 result = _accumulatedDelta;
        _accumulatedDelta = Vector2.zero;
        return result;
    }
}
 
/// Lives on TouchLookZone's dedicated UI GameObject (not on whatever
/// GameObject TouchLookZone itself is attached to) purely so Unity's event
/// system has something to call — pointer-event interfaces only fire on the
/// exact GameObject that was hit by the raycast. Just relays to the owner.
class TouchLookZoneForwarder : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
{
    public TouchLookZone Owner;
 
    public void OnPointerDown(PointerEventData eventData) => Owner?.HandlePointerDown(eventData);
    public void OnDrag(PointerEventData eventData)         => Owner?.HandleDrag(eventData);
    public void OnPointerUp(PointerEventData eventData)    => Owner?.HandlePointerUp(eventData);
}
 