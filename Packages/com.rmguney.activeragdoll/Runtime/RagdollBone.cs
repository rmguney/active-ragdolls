using System;
using UnityEngine;

namespace ActiveRagdolls
{
    /// <summary>States of an <see cref="ActiveRagdoll"/>.</summary>
    public enum RagdollState
    {
        /// <summary>Muscles and pins at full strength; the body follows the animation.</summary>
        Following,
        /// <summary>Pins weakened after a hit; the character recovers unless pushed further.</summary>
        Staggering,
        /// <summary>Pins off and muscles nearly limp; the body falls under gravity.</summary>
        Fallen,
        /// <summary>Muscles, then pins, blended back to full after a fall.</summary>
        GettingUp,
    }

    /// <summary>Body part groups; the profile sets muscle and pin strength per group.</summary>
    public enum BodyGroup
    {
        Hips,
        Spine,
        Head,
        Arm,
        Hand,
        Leg,
        Foot,
    }

    /// <summary>
    /// One simulated body part: its rigidbody and joint, the animated bone it follows and the
    /// visible bone it poses. Filled by <see cref="ActiveRagdoll.AutoMap"/>; can be edited by hand.
    /// </summary>
    [Serializable]
    public class RagdollBone
    {
        public string name;
        [Tooltip("Humanoid role of this bone, LastBone if unknown.")]
        public HumanBodyBones humanBone = HumanBodyBones.LastBone;
        [Tooltip("Group used for the profile's per-group muscle and pin settings.")]
        public BodyGroup group = BodyGroup.Spine;
        public Rigidbody body;
        [Tooltip("Joint to the parent body part. Empty on the root (hips).")]
        public ConfigurableJoint joint;
        [Tooltip("Animated bone this part follows.")]
        public Transform target;
        [Tooltip("Animated counterpart of the joint's connected body.")]
        public Transform targetParent;
        [Tooltip("Visible bone posed from this body. Empty when the body itself is the visible bone.")]
        public Transform visual;
        [Tooltip("Per-bone muscle strength, multiplied with the global and group weights.")]
        [Range(0, 1)] public float muscle = 1f;
        [Tooltip("Per-bone pin strength, multiplied with the global and group weights.")]
        [Range(0, 1)] public float pin = 1f;

        // Runtime state, rebuilt by ActiveRagdoll.Initialize.
        [NonSerialized] internal int index;
        [NonSerialized] internal int parent = -1;
        [NonSerialized] internal Quaternion jointFrame = Quaternion.identity;
        [NonSerialized] internal Quaternion jointStartLocal = Quaternion.identity;
        [NonSerialized] internal Quaternion targetToBodyRotation = Quaternion.identity;
        [NonSerialized] internal Vector3 targetToBodyPosition;
        [NonSerialized] internal Quaternion bodyToVisualRotation = Quaternion.identity;
        [NonSerialized] internal Vector3 bodyToVisualPosition;
        [NonSerialized] internal Vector3 targetPosition, previousTargetPosition, targetVelocity, targetAngularVelocity;
        [NonSerialized] internal Quaternion targetRotation = Quaternion.identity, previousTargetRotation = Quaternion.identity;
        [NonSerialized] internal float pinState = 1f, muscleState = 1f;
        [NonSerialized] internal float load = 1f, supportLoad = 1f, balanceLoad = 1f;
        [NonSerialized] internal int supportFoot = -1;
        [NonSerialized] internal float appliedSpring = -1f, appliedDamper = -1f;
        [NonSerialized] internal float physicalInertia;
        [NonSerialized] internal Vector3 getUpFrom;
        [NonSerialized] internal Quaternion appliedTargetRotation;
        [NonSerialized] internal Vector3 appliedTargetAngularVelocity;
        [NonSerialized] internal bool hasAppliedTarget;

        public bool IsValid => body != null && target != null;

        /// <summary>The simulated transform (the rigidbody's).</summary>
        public Transform physical => body != null ? body.transform : null;

        /// <summary>The physical transform of the joint's connected body, or null.</summary>
        public Transform PhysicalParent => joint != null && joint.connectedBody != null ? joint.connectedBody.transform : null;

        /// <summary>Current hit damage on this part's pin (1 = intact, 0 = fully unpinned).</summary>
        public float PinState => pinState;

        /// <summary>Current hit damage on this part's muscle (1 = intact).</summary>
        public float MuscleState => muscleState;

        /// <summary>World pose this body is driven towards (from the animation, updated every physics step).</summary>
        public Vector3 TargetPosition => targetPosition;
        public Quaternion TargetRotation => targetRotation;

        /// <summary>Default group for a humanoid bone.</summary>
        public static BodyGroup GroupOf(HumanBodyBones bone)
        {
            switch (bone)
            {
                case HumanBodyBones.Hips: return BodyGroup.Hips;
                case HumanBodyBones.Head:
                case HumanBodyBones.Neck: return BodyGroup.Head;
                case HumanBodyBones.LeftShoulder:
                case HumanBodyBones.RightShoulder:
                case HumanBodyBones.LeftUpperArm:
                case HumanBodyBones.RightUpperArm:
                case HumanBodyBones.LeftLowerArm:
                case HumanBodyBones.RightLowerArm: return BodyGroup.Arm;
                case HumanBodyBones.LeftHand:
                case HumanBodyBones.RightHand: return BodyGroup.Hand;
                case HumanBodyBones.LeftUpperLeg:
                case HumanBodyBones.RightUpperLeg:
                case HumanBodyBones.LeftLowerLeg:
                case HumanBodyBones.RightLowerLeg: return BodyGroup.Leg;
                case HumanBodyBones.LeftFoot:
                case HumanBodyBones.RightFoot:
                case HumanBodyBones.LeftToes:
                case HumanBodyBones.RightToes: return BodyGroup.Foot;
                default: return BodyGroup.Spine;
            }
        }
    }
}
