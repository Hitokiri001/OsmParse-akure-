using UnityEngine;

/// <summary>
/// Small adapter shared by the player and NPCs.  The controller is intentionally
/// parameter-based so its fallback motions can later be replaced by Mixamo clips
/// without changing gameplay scripts.
/// </summary>
public class HumanoidAnimationDriver : MonoBehaviour
{
    static readonly int SpeedHash = Animator.StringToHash("Speed");
    static readonly int GroundedHash = Animator.StringToHash("Grounded");
    static readonly int JumpHash = Animator.StringToHash("Jump");

    [Tooltip("Auto-found in children when left empty.")]
    public Animator Animator;

    void Awake()
    {
        if (Animator == null)
            Animator = GetComponentInChildren<Animator>();
    }

    public void SetMotion(float normalizedSpeed, bool grounded)
    {
        if (Animator == null || !Animator.isActiveAndEnabled)
            return;

        Animator.SetFloat(SpeedHash, Mathf.Clamp(normalizedSpeed, 0f, 2f), 0.1f, Time.deltaTime);
        Animator.SetBool(GroundedHash, grounded);
    }

    public void TriggerJump()
    {
        if (Animator != null && Animator.isActiveAndEnabled)
            Animator.SetTrigger(JumpHash);
    }
}
