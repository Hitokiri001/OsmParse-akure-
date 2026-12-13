// ThirdPersonController.cs
// Third-person character movement using Unity's built-in CharacterController.
// Reads all input from MobileInputReader — no Input System or touch code
// here, keeping movement logic fully decoupled from input source (mobile
// touch, Editor mouse/keyboard, or gamepad all arrive through the same
// MobileInputReader properties, see that file).
//
// Movement is camera-relative: joystick up moves in the direction the player
// is currently looking, and the character turns to face that travel direction.
// The Cinemachine FreeLook itself stays in world space, so a character turn
// does not pull the camera back behind its previous heading.

using UnityEngine;

[RequireComponent(typeof(CharacterController))]
public class ThirdPersonController : MonoBehaviour
{
    [Header("Wiring")]
    [Tooltip("Auto-found in the scene if not assigned.")]
    public MobileInputReader InputReader;

    [Tooltip("The rendered camera whose horizontal forward/right directions " +
             "define movement. Auto-found from the Main Camera if unassigned.")]
    public Transform CameraTransform;

    [Tooltip("Optional Animator bridge on this object or one of its children.")]
    public HumanoidAnimationDriver AnimationDriver;

    [Header("Movement")]
    public float WalkSpeed        = 3.5f;
    public float SprintSpeed      = 6.5f;
    public float RotationSpeedDeg = 540f; // how fast the character turns to face travel direction

    [Header("Jump / Gravity")]
    public float JumpHeight = 1.2f;
    public float Gravity    = -20f;

    [Tooltip("Small constant downward force applied while grounded — keeps " +
             "CharacterController.isGrounded reliable on slopes instead of " +
             "the character flickering between grounded/airborne each frame.")]
    public float GroundedStickForce = -2f;

    [Header("World Readiness")]
    [Tooltip("If true, movement/gravity/input stay completely frozen until " +
             "there's an actual terrain collider under the player — prevents " +
             "falling through unstreamed terrain. This deliberately only " +
             "depends on terrain (via a ground-check raycast), not on " +
             "vegetation/road streaming — those affect what's visible around " +
             "the player, not whether there's real ground to stand on. Set " +
             "false to skip this gating entirely (e.g. a test scene with a " +
             "flat plane already in place).")]
    public bool WaitForTerrain = true;

    [Tooltip("Layer mask used for the ground-check raycast during activation. " +
             "Restrict this to just your terrain layer if you have one set " +
             "up, to avoid a false hit against something else (e.g. the " +
             "player's own capsule, or an unrelated trigger volume).")]
    public LayerMask GroundLayerMask = ~0; // everything, by default

    CharacterController _controller;
    float _verticalVelocity;
    bool  _activated;

    void Awake()
    {
        _controller = GetComponent<CharacterController>();

        if (InputReader == null)
            InputReader = FindObjectOfType<MobileInputReader>();

        if (CameraTransform == null && Camera.main != null)
            CameraTransform = Camera.main.transform;

        if (AnimationDriver == null)
            AnimationDriver = GetComponentInChildren<HumanoidAnimationDriver>();

        // No terrain gate requested — behave as before, active immediately.
        _activated = !WaitForTerrain;

        // Disabling CharacterController also disables its collision
        // detection entirely — while frozen, this keeps the player's own
        // body from being a physical obstacle in the world, and critically
        // stops the activation raycast below from hitting itself instead of
        // real terrain (confirmed: it was hitting 'Player' directly, since
        // the ray passes straight through the player's own XZ position on
        // its way down).
        _controller.enabled = _activated;
    }

    void Update()
    {
        if (!_activated)
        {
            if (AnimationDriver != null)
                AnimationDriver.SetMotion(0f, false);
            TryActivate();
            return; // frozen — no gravity, no movement, no jump — until ready
        }

        if (InputReader == null) return;

        ApplyGravityAndJump();
        Move();
    }

    /// Called every frame while frozen. SRTMHeightmap.IsLoaded only means the
    /// raw elevation DATA exists — it says nothing about whether LandLoader
    /// has actually built and uploaded a terrain MESH (with an active
    /// collider) at the player's specific location yet, which happens later
    /// and is chunk-streaming dependent. Snapping straight to the heightmap's
    /// Y value can place the player exactly where the ground WILL be, with
    /// nothing solid there YET — which reads as falling through terrain the
    /// instant control is handed over. A downward raycast confirms a real
    /// collider is physically present before activating, using the
    /// heightmap only as a reasonable starting height to cast the ray from.
    void TryActivate()
    {
        if (SRTMHeightmap.Instance == null || !SRTMHeightmap.Instance.IsLoaded) return;

        float approxY = SRTMHeightmap.Instance.GetElevation(transform.position.x, transform.position.z);
        Vector3 rayStart = new Vector3(transform.position.x, approxY + 500f, transform.position.z);

        // Temporarily disable our own CharacterController — its capsule
        // shape is a valid raycast target while enabled, and the ray
        // necessarily passes through the player's own current Y position on
        // its way down from high above. Confirmed happening: log showed
        // "Activated on 'Player'", meaning the ray hit its own body instead
        // of the real terrain below it.
        _controller.enabled = false;
        bool hitSomething = Physics.Raycast(rayStart, Vector3.down, out RaycastHit hit, 1000f,
                                             GroundLayerMask, QueryTriggerInteraction.Ignore);
        _controller.enabled = true;

        if (!hitSomething)
            return; // heightmap data exists, but no solid collider here yet — keep waiting

        transform.position = hit.point + Vector3.up * (_controller.height * 0.5f);
        _activated = true;

        Debug.Log($"[ThirdPersonController] Activated on '{hit.collider.name}' " +
                  $"(layer {LayerMask.LayerToName(hit.collider.gameObject.layer)}) at Y={hit.point.y:F1}");
    }

    void Move()
    {
        Vector2 moveInput = InputReader.MoveInput;
        Vector3 moveDir = GetCameraRelativeDirection(moveInput);

        if (moveDir.sqrMagnitude > 1f)
            moveDir.Normalize(); // diagonal joystick input can exceed length 1

        float   speed              = InputReader.SprintHeld ? SprintSpeed : WalkSpeed;
        Vector3 horizontalVelocity = moveDir * speed;

        if (moveDir.sqrMagnitude > 0.0001f)
        {
            Quaternion targetRot = Quaternion.LookRotation(moveDir, Vector3.up);
            transform.rotation = Quaternion.RotateTowards(
                transform.rotation, targetRot, RotationSpeedDeg * Time.deltaTime);
        }

        Vector3 finalVelocity = horizontalVelocity + Vector3.up * _verticalVelocity;
        _controller.Move(finalVelocity * Time.deltaTime);

        if (AnimationDriver != null)
        {
            float animationSpeed = moveDir.magnitude * (InputReader.SprintHeld ? 2f : 1f);
            AnimationDriver.SetMotion(animationSpeed, _controller.isGrounded);
        }
    }

    Vector3 GetCameraRelativeDirection(Vector2 moveInput)
    {
        if (CameraTransform == null && Camera.main != null)
            CameraTransform = Camera.main.transform;

        if (CameraTransform == null)
            return new Vector3(moveInput.x, 0f, moveInput.y);

        // Ignore camera pitch: looking toward the ground or sky must not
        // cause movement to gain a vertical component or slow down.
        Vector3 cameraForward = Vector3.ProjectOnPlane(CameraTransform.forward, Vector3.up).normalized;
        Vector3 cameraRight   = Vector3.ProjectOnPlane(CameraTransform.right, Vector3.up).normalized;

        return cameraRight * moveInput.x + cameraForward * moveInput.y;
    }

    void ApplyGravityAndJump()
    {
        bool grounded = _controller.isGrounded;

        if (grounded && _verticalVelocity < 0f)
            _verticalVelocity = GroundedStickForce;

        if (grounded && InputReader.ConsumeJumpPressed())
        {
            // v = sqrt(2 * g * h) — standard projectile jump-height formula
            _verticalVelocity = Mathf.Sqrt(JumpHeight * -2f * Gravity);
            if (AnimationDriver != null)
                AnimationDriver.TriggerJump();
        }

        _verticalVelocity += Gravity * Time.deltaTime;
    }
}
