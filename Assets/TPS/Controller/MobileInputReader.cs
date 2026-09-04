
// MobileInputReader.cs
// Central owner of the generated Input Actions asset (NewActions). Exposes a
// clean, source-agnostic API for the character controller / camera to read
// from next — gameplay code should never touch InputAction callbacks or
// Input System types directly, just MoveInput / LookInput / SprintHeld /
// ConsumeJumpPressed().
//
// Look combines three sources every frame, each gated appropriately for its
// own input model:
//   - Touch:   TouchLookZone (screen-region drag detector) — gated by "did
//              a drag start on the right half of the screen".
//   - Mouse:   read directly from the Mouse device, gated by "is the right
//              mouse button currently held" (Editor/PC testing convenience;
//              deliberately NOT routed through the Look action, since an
//              ungated <Mouse>/delta binding would rotate the camera from
//              any mouse movement at all, including just moving the cursor
//              to click a UI button).
//   - Gamepad: read through the Look action (bound to <Gamepad>/rightStick
//              only) — always-on, no gating needed, since tilting the stick
//              IS the deliberate gesture.
// On a real device only the touch source is ever non-zero, so this needs no
// platform branching.
//
// Requires: NewActions.cs regenerated from New Actions.inputactions (Unity
// does this automatically on import as long as "Generate C# Class" is
// checked on the asset's importer — it already was, based on the existing
// generated file).
 
using UnityEngine;
using UnityEngine.InputSystem;
 
public class MobileInputReader : MonoBehaviour, NewActions.IPlayerActions, NewActions.IMetaActions
{
    [Header("Wiring")]
    [Tooltip("Screen-region drag zone supplying Look input on touch devices. " +
             "Auto-found in the scene if not assigned.")]
    public TouchLookZone TouchLook;
 
    [Tooltip("Toggled by the ToggleProfiler action — shows/hides the on-device " +
             "FPS/CPU/GPU/RAM overlay. Auto-found in the scene if not assigned.")]
    public DeviceStatsOverlay StatsOverlay;
 
    NewActions _actions;
 
    // ── Public read API for gameplay code ───────────────────────────────
 
    public Vector2 MoveInput  { get; private set; }
    public Vector2 LookInput  { get; private set; }
    public bool    SprintHeld { get; private set; }
 
    /// True from the frame Jump was pressed until consumed — call
    /// ConsumeJumpPressed() once per read so a single press can't be
    /// double-counted across multiple systems checking the same frame.
    public bool JumpPressedThisFrame { get; private set; }
 
    public bool ConsumeJumpPressed()
    {
        bool was = JumpPressedThisFrame;
        JumpPressedThisFrame = false;
        return was;
    }
 
    // ── Lifecycle ─────────────────────────────────────────────────────────
 
    void Awake()
    {
        _actions = new NewActions();
 
        if (TouchLook == null)   TouchLook   = FindObjectOfType<TouchLookZone>();
        if (StatsOverlay == null) StatsOverlay = FindObjectOfType<DeviceStatsOverlay>();
 
        _actions.Player.AddCallbacks(this);
        _actions.Meta.AddCallbacks(this);
    }
 
    void OnEnable()
    {
        _actions.Player.Enable();
        _actions.Meta.Enable();
    }
 
    void OnDisable()
    {
        _actions.Player.Disable();
        _actions.Meta.Disable();
    }
 
    void OnDestroy()
    {
        _actions.Player.RemoveCallbacks(this);
        _actions.Meta.RemoveCallbacks(this);
        _actions.Dispose();
    }
 
    void Update()
    {
        // Combine mobile touch-drag look with PC/gamepad look — see file
        // header. Read here rather than in OnLook() below since a drag
        // delta needs to be sampled once per frame, not once per input event.
        Vector2 touchLook = TouchLook != null ? TouchLook.ConsumeDelta() : Vector2.zero;
 
        // PC/Editor convenience: right-click-drag rotates the camera,
        // mirroring TouchLookZone's "must start a drag" gate. Read directly
        // from the Mouse device rather than through the Look action —
        // without this gate, ANY mouse movement anywhere on screen (even
        // just moving the cursor to click a UI button) would spuriously
        // rotate the camera, which is exactly the "doesn't care if I want
        // to rotate" bug this replaces.
        Vector2 mouseLook = Vector2.zero;
        if (Mouse.current != null && Mouse.current.rightButton.isPressed)
            mouseLook = Mouse.current.delta.ReadValue();
 
        // Gamepad right stick is a different intent model — tilting it IS
        // the deliberate gesture, no press-and-drag gate needed — so it's
        // read unconditionally through the Look action (bound only to
        // <Gamepad>/rightStick now; the Mouse binding was removed from the
        // action in favour of the gated read above).
        Vector2 gamepadLook = _actions.Player.Look.ReadValue<Vector2>();
 
        LookInput = touchLook + mouseLook + gamepadLook;
    }
 
    // ── NewActions.IPlayerActions ────────────────────────────────────────
 
    public void OnMove(InputAction.CallbackContext context)
    {
        MoveInput = context.ReadValue<Vector2>();
    }
 
    public void OnLook(InputAction.CallbackContext context)
    {
        // Intentionally empty — Look is read directly in Update() above so
        // it can be combined with TouchLookZone's delta. Required by the
        // generated interface regardless.
    }
 
    public void OnJump(InputAction.CallbackContext context)
    {
        if (context.performed)
            JumpPressedThisFrame = true;
    }
 
    public void OnSprint(InputAction.CallbackContext context)
    {
        SprintHeld = context.ReadValueAsButton();
    }
 
    // ── NewActions.IMetaActions ───────────────────────────────────────────
 
    public void OnExit(InputAction.CallbackContext context)
    {
        if (!context.performed) return;
 
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }
 
    public void OnToggleProfiler(InputAction.CallbackContext context)
    {
        if (!context.performed) return;
        if (StatsOverlay != null)
            StatsOverlay.Toggle();
    }
}