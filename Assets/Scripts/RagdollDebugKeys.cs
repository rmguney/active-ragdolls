using ActiveRagdolls;
using UnityEngine;

/// <summary>
/// Keys for trying the ragdoll API: F fall, G get up, P push, T stagger, left mouse button throws a ball from
/// the camera.
/// </summary>
public class RagdollDebugKeys : MonoBehaviour
{
    public ActiveRagdoll ragdoll;
    [Tooltip("Impulse for P (N·s).")]
    public float pushImpulse = 60f;
    [Tooltip("Ball thrown with the left mouse button.")]
    public float ballMass = 4f;
    public float ballSpeed = 16f;
    public float ballRadius = 0.2f;
    public Material ballMaterial;

    void Update()
    {
        if (ragdoll == null) return;
        if (Input.GetKeyDown(KeyCode.F)) ragdoll.Fall();
        if (Input.GetKeyDown(KeyCode.G)) ragdoll.GetUp();
        if (Input.GetKeyDown(KeyCode.T)) ragdoll.Stagger();
        if (Input.GetKeyDown(KeyCode.P)) Push();
        if (Input.GetMouseButtonDown(0) && Camera.main != null && !OverGui()) ThrowBall(Camera.main.ScreenPointToRay(Input.mousePosition));
    }

    /// <summary>Pushes the character's upper body backwards.</summary>
    public void Push()
    {
        Vector3 dir = ragdoll.TargetMover != null ? -ragdoll.TargetMover.forward : Vector3.back;
        ragdoll.ApplyImpulse(HumanBodyBones.Chest, dir * pushImpulse);
    }

    /// <summary>Throws a ball along the ray.</summary>
    public Rigidbody ThrowBall(Ray ray)
    {
        var ball = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        ball.name = "Ball";
        ball.transform.localScale = Vector3.one * ballRadius * 2f;
        ball.transform.position = ray.origin + ray.direction * 0.5f;
        if (ballMaterial != null) ball.GetComponent<Renderer>().sharedMaterial = ballMaterial;
        int props = LayerMask.NameToLayer("Props");
        if (props >= 0) ball.layer = props;
        var rb = ball.AddComponent<Rigidbody>();
        rb.mass = ballMass;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        rb.SetVelocity(ray.direction * ballSpeed);
        Destroy(ball, 8f);
        return rb;
    }

    static bool OverGui() => PlaygroundHUD.PointerOverPanel;
}
