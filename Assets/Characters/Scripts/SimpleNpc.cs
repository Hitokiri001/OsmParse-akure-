using UnityEngine;

[RequireComponent(typeof(CharacterController))]
[RequireComponent(typeof(HumanoidAnimationDriver))]
public class SimpleNpc : MonoBehaviour
{
    [Header("Wander")]
    [Min(0.5f)] public float MinWanderDistance = 2f;
    [Min(1f)] public float MaxWanderDistance = 7f;
    [Min(0.1f)] public float WalkSpeed = 1.6f;
    [Min(0.1f)] public float TurnSpeed = 360f;

    [Header("Jump")]
    [Range(0f, 1f)] public float JumpChancePerDestination = 0.2f;
    [Min(0.1f)] public float JumpHeight = 0.65f;
    public float Gravity = -20f;

    CharacterController _controller;
    HumanoidAnimationDriver _animationDriver;
    Vector3 _home;
    Vector3 _destination;
    float _verticalVelocity;
    float _nextDestinationTime;

    void Awake()
    {
        _controller = GetComponent<CharacterController>();
        _animationDriver = GetComponent<HumanoidAnimationDriver>();
        _home = transform.position;
        PickDestination(immediate: true);
    }

    void Update()
    {
        bool grounded = _controller.isGrounded;
        if (grounded && _verticalVelocity < 0f)
            _verticalVelocity = -2f;

        if (grounded && Time.time >= _nextDestinationTime)
        {
            if (Random.value < JumpChancePerDestination)
            {
                _verticalVelocity = Mathf.Sqrt(JumpHeight * -2f * Gravity);
                _animationDriver.TriggerJump();
            }
            PickDestination(immediate: false);
        }

        Vector3 horizontal = _destination - transform.position;
        horizontal.y = 0f;
        if (horizontal.sqrMagnitude > 0.08f)
        {
            Vector3 direction = horizontal.normalized;
            Quaternion desiredRotation = Quaternion.LookRotation(direction, Vector3.up);
            transform.rotation = Quaternion.RotateTowards(transform.rotation, desiredRotation, TurnSpeed * Time.deltaTime);
            _controller.Move(direction * WalkSpeed * Time.deltaTime);
        }

        _verticalVelocity += Gravity * Time.deltaTime;
        _controller.Move(Vector3.up * (_verticalVelocity * Time.deltaTime));
        _animationDriver.SetMotion(horizontal.sqrMagnitude > 0.08f ? 0.65f : 0f, grounded);
    }

    void PickDestination(bool immediate)
    {
        Vector2 offset = Random.insideUnitCircle;
        if (offset.sqrMagnitude < 0.001f)
            offset = Vector2.right;
        offset = offset.normalized * Random.Range(MinWanderDistance, MaxWanderDistance);
        _destination = _home + new Vector3(offset.x, 0f, offset.y);
        _nextDestinationTime = Time.time + (immediate ? 0f : Random.Range(2.5f, 6f));
    }
}
