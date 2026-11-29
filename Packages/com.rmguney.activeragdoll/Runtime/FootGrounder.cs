using UnityEngine;

namespace ActiveRagdolls
{
    /// <summary>
    /// Foot IK for the animated target of a humanoid: planted feet are placed on the surface under them (stairs,
    /// slopes, edges) and the hips are lowered by the larger drop, so the physical feet the ragdoll drives towards
    /// them stand on the ground instead of hovering. Needs "IK Pass" on the Animator layer.
    /// </summary>
    [RequireComponent(typeof(Animator))]
    [AddComponentMenu("Active Ragdolls/Foot Grounder")]
    public class FootGrounder : MonoBehaviour
    {
        [Tooltip("Surfaces the feet stand on.")]
        public LayerMask groundLayers = 1;
        [Tooltip("How far (m) above and below the animated foot to look for ground.")]
        [Min(0)] public float reach = 0.5f;
        [Tooltip("An animated foot lower than this (m) above the character's base counts as planted and is grounded fully; " +
                 "higher feet are grounded less, so steps keep their swing.")]
        [Min(0.01f)] public float plantedHeight = 0.12f;
        [Tooltip("How far (m) ahead of each foot to look for a step up. A swinging foot is lifted over it, so the toes " +
                 "of the physical foot do not catch on the edge.")]
        [Min(0)] public float lookAhead = 0.25f;
        [Tooltip("Seconds of travel added to Look Ahead, so a running foot sees the step it will reach.")]
        [Min(0)] public float lookAheadTime = 0.12f;
        [Tooltip("The hips are lowered at most this far (m) for a foot's lower ground; deeper drops are left to the legs.")]
        [Min(0)] public float maxHipsDrop = 0.35f;
        [Tooltip("How quickly the hips follow the ground offset (1/s).")]
        [Min(0)] public float hipsSpeed = 12f;
        [Range(0, 1)] public float weight = 1f;

        Animator animator;
        CharacterController controller;
        float ankleHeight = -1f, hipsOffset, speed, verticalSpeed, active, groundedBlend = 1f, airborneTime;
        Vector3 lastPosition;
        bool hasLastPosition;

        void Awake()
        {
            animator = GetComponent<Animator>();
            controller = GetComponentInParent<CharacterController>();
        }

        void OnAnimatorIK(int layer)
        {
            if (weight <= 0f || !animator.isHuman) return;
            Vector3 up = transform.up;
            if (hasLastPosition && Time.deltaTime > 0f)
            {
                speed = Vector3.ProjectOnPlane(transform.position - lastPosition, up).magnitude / Time.deltaTime;
                verticalSpeed = Vector3.Dot(transform.position - lastPosition, up) / Time.deltaTime;
            }
            lastPosition = transform.position;
            hasLastPosition = true;
            float baseY = Vector3.Dot(transform.position, up);
            if (ankleHeight < 0f)
            {
                // Ankle height above the soles in the first standing pose.
                ankleHeight = Mathf.Max(0.02f, Mathf.Min(
                    Vector3.Dot(animator.GetIKPosition(AvatarIKGoal.LeftFoot), up),
                    Vector3.Dot(animator.GetIKPosition(AvatarIKGoal.RightFoot), up)) - baseY);
            }
            // In the air (jumping, falling off a ledge) there is nothing to stand on; grounding the feet then only drags
            // the body's legs down. A short hold rides over the controller's grounded flag flickering on steps down.
            airborneTime = controller != null && !controller.isGrounded ? airborneTime + Time.deltaTime : 0f;
            bool airborne = airborneTime > 0.1f || (airborneTime > 0f && verticalSpeed > 0.5f);
            groundedBlend = airborne ? 0f : Mathf.MoveTowards(groundedBlend, 1f, Time.deltaTime * 8f);
            active = weight * groundedBlend;
            Ground(AvatarIKGoal.LeftFoot, up, baseY, out float dl, out float wl);
            Ground(AvatarIKGoal.RightFoot, up, baseY, out float dr, out float wr);
            // Lower the hips so the lower foot can reach its ground; never raise them (the controller holds the height).
            float goal = Mathf.Max(-maxHipsDrop, Mathf.Min(0f, Mathf.Min(dl * wl, dr * wr))) * active;
            hipsOffset = Mathf.MoveTowards(hipsOffset, goal, hipsSpeed * Time.deltaTime);
            animator.bodyPosition += up * hipsOffset;
        }

        void Ground(AvatarIKGoal goal, Vector3 up, float baseY, out float drop, out float plant)
        {
            Vector3 foot = animator.GetIKPosition(goal);
            float lift = Vector3.Dot(foot, up) - baseY - ankleHeight;
            plant = Mathf.Clamp01(1f - lift / plantedHeight);
            drop = 0f;
            if (!Physics.Raycast(foot + up * reach, -up, out var hit, reach * 2f + ankleHeight, groundLayers, QueryTriggerInteraction.Ignore))
            {
                animator.SetIKPositionWeight(goal, 0f);
                animator.SetIKRotationWeight(goal, 0f);
                return;
            }
            drop = Vector3.Dot(hit.point, up) - baseY; // ground under this foot relative to the character's base
            float w = plant * active;
            // A step up just ahead: lift the foot onto it whether it is planted or swinging.
            Vector3 ahead = Vector3.ProjectOnPlane(transform.forward, up).normalized * (lookAhead + speed * lookAheadTime);
            if (Physics.Raycast(foot + ahead + up * reach, -up, out var front, reach * 2f + ankleHeight, groundLayers, QueryTriggerInteraction.Ignore))
            {
                float step = Vector3.Dot(front.point, up) - baseY;
                if (step > drop + 0.02f && step > 0f)
                {
                    drop = step;
                    w = active;
                }
            }
            // The animated foot, moved by the height of the ground under it (the hips are lowered for the lower foot).
            animator.SetIKPosition(goal, foot + up * drop);
            animator.SetIKPositionWeight(goal, w);
            Quaternion tilt = Quaternion.FromToRotation(up, hit.normal);
            animator.SetIKRotation(goal, tilt * animator.GetIKRotation(goal));
            animator.SetIKRotationWeight(goal, w);
        }
    }
}
