using ActiveRagdolls;
using UnityEngine;

/// <summary>
/// Moves the animated target of an active ragdoll (animation-first): a CharacterController moves this object in
/// step with physics, the Animator blends idle, walk, jog and sprint by speed (its thresholds are the clips' own
/// ground speeds, so planted feet stay put), and the ActiveRagdoll makes the physical body follow. Input pauses while
/// the ragdoll is down. Animator parameters (both optional): Speed (float, m/s), Grounded (bool).
/// </summary>
public class MannequinController : MonoBehaviour
{
    [Tooltip("Normal movement speed (m/s).")]
    public float speed = 3.5f;
    [Tooltip("Speed multiplier while sprinting (Left Shift).")]
    public float sprintMultiplier = 1.9f;
    [Tooltip("Speed while walking (Left Ctrl).")]
    public float walkSpeed = 1f;
    [Tooltip("How quickly the character speeds up (m/s²).")]
    public float acceleration = 10f;
    [Tooltip("How quickly the character slows down (m/s²). Gentler than speeding up, so the body's momentum can follow.")]
    public float deceleration = 7f;
    [Tooltip("Turn rate towards the movement direction (deg/s).")]
    public float turnSpeed = 540f;
    public float gravity = -9.81f;
    public float jumpHeight = 1f;
    [Tooltip("Speed multiplier while the ragdoll is staggering, so the target does not run away from the weakened body.")]
    [Range(0, 1)] public float staggerSpeedMultiplier = 0.5f;
    [Tooltip("Ragdoll following this target. Optional: movement pauses while it is fallen or getting up.")]
    public ActiveRagdoll ragdoll;
    [Tooltip("Movement is relative to this camera's view. Defaults to Camera.main.")]
    public Transform cameraTransform;
    [Tooltip("Read keyboard input (WASD/arrows, Left Shift, Left Ctrl, Space). Turn off for AI-driven copies.")]
    public bool readInput = true;
    [Tooltip("Movement input used when Read Input is off (x = right, y = forward), e.g. from AI or tests.")]
    public Vector2 moveInput;
    [Tooltip("Sprint input used when Read Input is off.")]
    public bool sprintInput;
    [Tooltip("Walk input used when Read Input is off.")]
    public bool walkInput;

    Vector3 planarVelocity;
    float verticalVelocity;
    bool jumpRequested;
    CharacterController controller;
    Animator animator;
    bool hasSpeed, hasGrounded;
    static readonly int SpeedParam = Animator.StringToHash("Speed");
    static readonly int GroundedParam = Animator.StringToHash("Grounded");

    /// <summary>Requests a jump on the next physics step (used when Read Input is off).</summary>
    public void Jump() => jumpRequested = true;

    void Awake()
    {
        controller = GetComponent<CharacterController>();
        if (controller == null)
        {
            controller = gameObject.AddComponent<CharacterController>();
            controller.height = 1.8f;
            controller.radius = 0.3f;
        }
        // The default 0.001 m drops small per-step moves.
        controller.minMoveDistance = 0f;
        // A CharacterController rests Skin Width above the ground; lift the capsule by it so the animated feet touch the floor.
        controller.center = new Vector3(controller.center.x, controller.height * 0.5f + controller.skinWidth, controller.center.z);

        animator = GetComponent<Animator>();
        if (animator != null)
        {
            animator.applyRootMotion = false; // the controller moves the character
            foreach (var p in animator.parameters)
            {
                if (p.nameHash == SpeedParam && p.type == AnimatorControllerParameterType.Float) hasSpeed = true;
                if (p.nameHash == GroundedParam && p.type == AnimatorControllerParameterType.Bool) hasGrounded = true;
            }
        }
        if (ragdoll == null) ragdoll = GetComponentInParent<ActiveRagdoll>();
        if (cameraTransform == null && Camera.main != null) cameraTransform = Camera.main.transform;
    }

    void Update()
    {
        if (!readInput) return;
        moveInput = new Vector2(Input.GetAxis("Horizontal"), Input.GetAxis("Vertical"));
        sprintInput = Input.GetKey(KeyCode.LeftShift);
        walkInput = Input.GetKey(KeyCode.LeftControl);
        if (Input.GetButtonDown("Jump")) jumpRequested = true;
    }

    /// <summary>Moves the target to a new pose at once (e.g. a respawn) without carrying over its velocity.</summary>
    public void Teleport(Vector3 position, Quaternion rotation)
    {
        controller.enabled = false;
        transform.SetPositionAndRotation(position, rotation);
        controller.enabled = true;
        planarVelocity = Vector3.zero;
        verticalVelocity = 0f;
    }

    // Moving in FixedUpdate keeps the animated target in step with the physics the ragdoll runs on.
    void FixedUpdate()
    {
        float dt = Time.fixedDeltaTime;
        bool canMove = ragdoll == null || ragdoll.CanMove;
        bool grounded = controller.isGrounded;
        if (grounded && verticalVelocity < 0f) verticalVelocity = -2f;

        Vector3 wish = Vector3.zero;
        if (canMove)
        {
            var input = Vector3.ClampMagnitude(new Vector3(moveInput.x, 0f, moveInput.y), 1f);
            if (cameraTransform != null)
            {
                Vector3 fwd = Vector3.ProjectOnPlane(cameraTransform.forward, Vector3.up).normalized;
                Vector3 right = Vector3.ProjectOnPlane(cameraTransform.right, Vector3.up).normalized;
                wish = right * input.x + fwd * input.z;
            }
            else wish = transform.right * input.x + transform.forward * input.z;

            if (wish.sqrMagnitude > 0.0001f)
            {
                var look = Quaternion.LookRotation(wish.normalized, Vector3.up);
                transform.rotation = Quaternion.RotateTowards(transform.rotation, look, turnSpeed * dt);
            }
            if (jumpRequested && grounded)
            {
                verticalVelocity = Mathf.Sqrt(jumpHeight * -2f * gravity);
                // Launch the physical body too, so it flies the same arc instead of being dragged up by its pins.
                if (ragdoll != null) ragdoll.AddVelocity(Vector3.up * verticalVelocity);
            }
        }
        jumpRequested = false;

        float s = walkInput ? walkSpeed : speed * (canMove && sprintInput ? sprintMultiplier : 1f);
        if (ragdoll != null && ragdoll.State == RagdollState.Staggering) s *= staggerSpeedMultiplier;
        Vector3 desired = wish * s;
        float rate = desired.sqrMagnitude >= planarVelocity.sqrMagnitude ? acceleration : deceleration;
        planarVelocity = Vector3.MoveTowards(planarVelocity, desired, rate * dt);
        verticalVelocity += gravity * dt;
        controller.Move((planarVelocity + Vector3.up * verticalVelocity) * dt);

        if (animator != null)
        {
            if (hasSpeed) animator.SetFloat(SpeedParam, planarVelocity.magnitude);
            if (hasGrounded) animator.SetBool(GroundedParam, grounded);
        }
    }
}
