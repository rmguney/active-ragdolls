using UnityEngine;

/// <summary>Sample third-person camera: orbits the target with the mouse (hold right button) and follows smoothly.</summary>
public class FollowCamera : MonoBehaviour
{
    public Transform target;
    public Vector3 lookOffset = new Vector3(0, 1.2f, 0);
    public float distance = 5f;
    public float yaw = 0f;
    public float pitch = 20f;
    public float mouseSensitivity = 3f;
    public float smoothTime = 0.12f;

    Vector3 velocity;

    void LateUpdate()
    {
        if (target == null) return;
        if (Input.GetMouseButton(1))
        {
            yaw += Input.GetAxis("Mouse X") * mouseSensitivity;
            pitch = Mathf.Clamp(pitch - Input.GetAxis("Mouse Y") * mouseSensitivity, -10f, 75f);
        }
        distance = Mathf.Clamp(distance - Input.mouseScrollDelta.y * 0.5f, 2f, 15f);

        Vector3 focus = target.position + lookOffset;
        Quaternion rot = Quaternion.Euler(pitch, yaw, 0f);
        Vector3 desired = focus - rot * Vector3.forward * distance;
        transform.position = Vector3.SmoothDamp(transform.position, desired, ref velocity, smoothTime);
        transform.rotation = Quaternion.LookRotation(focus - transform.position, Vector3.up);
    }
}
