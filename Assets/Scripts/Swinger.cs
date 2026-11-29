using UnityEngine;

/// <summary>
/// Moves a kinematic rigidbody in a loop so it can hit physics characters: spins about an axis, or swings back
/// and forth like a pendulum hammer.
/// </summary>
[RequireComponent(typeof(Rigidbody))]
public class Swinger : MonoBehaviour
{
    public enum Mode { Spin, Pendulum }

    public Mode mode = Mode.Pendulum;
    [Tooltip("Local axis of rotation.")]
    public Vector3 axis = Vector3.forward;
    [Tooltip("Spin: degrees per second. Pendulum: swing amplitude in degrees.")]
    public float amount = 60f;
    [Tooltip("Pendulum period (s).")]
    [Min(0.1f)] public float period = 2.5f;

    Rigidbody body;
    Quaternion start;
    float time;

    void Awake()
    {
        body = GetComponent<Rigidbody>();
        body.isKinematic = true;
        body.interpolation = RigidbodyInterpolation.Interpolate;
        start = transform.localRotation;
    }

    void FixedUpdate()
    {
        time += Time.fixedDeltaTime;
        float angle = mode == Mode.Spin ? amount * time : amount * Mathf.Sin(2f * Mathf.PI * time / period);
        var local = start * Quaternion.AngleAxis(angle, axis);
        body.MoveRotation(transform.parent != null ? transform.parent.rotation * local : local);
    }
}
