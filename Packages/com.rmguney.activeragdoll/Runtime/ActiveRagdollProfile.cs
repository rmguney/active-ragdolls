using System;
using System.Collections.Generic;
using UnityEngine;

namespace ActiveRagdolls
{
    /// <summary>
    /// Tuning for an <see cref="ActiveRagdoll"/>. Gains are given as natural frequency (Hz) and damping
    /// ratio and applied as accelerations, so the same profile behaves the same on light and heavy
    /// characters and on every limb. One profile can be shared by many characters and edited in play mode.
    /// </summary>
    [CreateAssetMenu(menuName = "Active Ragdolls/Profile", fileName = "ActiveRagdollProfile")]
    public class ActiveRagdollProfile : ScriptableObject
    {
        /// <summary>Muscle and pin weights of one <see cref="BodyGroup"/>.</summary>
        [Serializable]
        public struct GroupSettings
        {
            public BodyGroup group;
            [Tooltip("Muscle (joint drive) strength of this group.")]
            [Range(0, 1)] public float muscle;
            [Tooltip("Muscle frequency of this group as a fraction of the profile's muscle frequency. Lower lets the part lag and sway.")]
            [Range(0, 2)] public float stiffness;
            [Tooltip("Damping of this group's muscles as a multiple of the profile's damping ratio (lower = springy follow-through).")]
            [Range(0, 2)] public float damping;
            [Tooltip("How strongly these bodies are pulled to the animated position in world space.")]
            [Range(0, 1)] public float pinPosition;
            [Tooltip("How strongly these bodies are turned to the animated orientation in world space.")]
            [Range(0, 1)] public float pinRotation;

            public GroupSettings(BodyGroup group, float muscle, float stiffness, float damping, float pinPosition, float pinRotation)
            {
                this.group = group;
                this.muscle = muscle;
                this.stiffness = stiffness;
                this.damping = damping;
                this.pinPosition = pinPosition;
                this.pinRotation = pinRotation;
            }
        }

        /// <summary>Per-bone multipliers on top of the group settings.</summary>
        [Serializable]
        public class BoneOverride
        {
            [Tooltip("Humanoid bone this override applies to. LastBone = match by name instead.")]
            public HumanBodyBones humanBone = HumanBodyBones.LastBone;
            [Tooltip("Used when Human Bone is LastBone: applies to bones whose name contains this text.")]
            public string nameContains = "";
            [Min(0)] public float muscleMultiplier = 1f;
            [Min(0)] public float pinMultiplier = 1f;

            public bool Matches(RagdollBone bone)
            {
                if (humanBone != HumanBodyBones.LastBone) return bone.humanBone == humanBone;
                return !string.IsNullOrEmpty(nameContains) && bone.name.IndexOf(nameContains, StringComparison.OrdinalIgnoreCase) >= 0;
            }
        }

        [Header("Muscles (joint drives towards the animated local rotation)")]
        [Tooltip("Natural frequency of the joint drives at full strength (Hz). Higher follows the animation more tightly.")]
        [Min(0)] public float muscleFrequency = 8f;
        [Tooltip("Damping ratio of the joint drives (1 = critically damped).")]
        [Min(0)] public float muscleDampingRatio = 1f;
        [Tooltip("Scale each joint's drive by the inertia of the limb chain it moves, so hips and shoulders are as quick as wrists.")]
        public bool inertiaCompensation = true;
        [Tooltip("Upper bound for the inertia compensation factor.")]
        [Min(1)] public float maxInertiaCompensation = 30f;
        [Tooltip("Stance legs (foot on the ground) are driven as if they carried the whole body, so they hold its weight instead of buckling.")]
        public bool stanceSupport = true;
        [Tooltip("Upper bound for the stance-leg compensation factor.")]
        [Min(1)] public float maxSupportCompensation = 80f;
        [Tooltip("Each muscle also holds up the weight of the parts it moves (joint-space gravity compensation), so soft " +
                 "muscles sway and spring back instead of sagging. Only while standing, and scaled with muscle strength.")]
        [Range(0, 1)] public float muscleGravityCompensation = 1f;
        [Tooltip("Feed the animated joint velocity forward so fast motion does not lag.")]
        public bool velocityFeedForward = true;

        [Header("Pins (world-space pull towards the animated pose)")]
        [Tooltip("Natural frequency of the pins (Hz).")]
        [Min(0)] public float pinFrequency = 4f;
        [Min(0)] public float pinDampingRatio = 1f;
        [Tooltip("Largest acceleration a pin may apply (in g). Keeps the character from being yanked around; hits stronger than this win.")]
        [Min(0)] public float maxPinAcceleration = 3f;
        [Tooltip("The hips pin moves the whole body (force scaled by the total mass), like a constraint from the animated hips. " +
                 "Off: it only moves the hips body and the legs must carry the rest.")]
        public bool hipsPinCarriesBody = true;
        [Tooltip("Share of the hips pin's whole-body force applied to every body by its mass instead of through the hips. " +
                 "0 = all through the hips (the trunk whips on every change of speed), 1 = the body moves as a unit " +
                 "(only hits and gravity bend it).")]
        [Range(0, 1)] public float hipsPinSpread = 0.5f;
        [Tooltip("The hips pin only carries the whole body while a leg supports it: a grounded foot within this distance (m) " +
                 "of an animated foot that is planted. Sweep or kick the feet away and the body is left to gravity, so it trips.")]
        [Min(0)] public float supportDistance = 0.45f;
        [Tooltip("How long (s) the body may go without a supporting leg, while the animation stands on the ground, before " +
                 "the hips pin stops carrying it.")]
        [Min(0)] public float supportLossTime = 0.2f;
        [Tooltip("Seconds the body may stand without a supporting leg before it falls, so it never hangs half-held; " +
                 "getting up then puts it back on its feet.")]
        [Min(0.1f)] public float maxUnsupportedTime = 1.5f;
        [Tooltip("Speed change of the whole body (m/s) from hits to the legs and feet that trips the character: its legs " +
                 "are knocked from under it, so it falls the way they were swept instead of being held up by its hips.")]
        [Min(0)] public float tripSpeed = 0.8f;
        [Tooltip("How much a hit to a leg or foot also weakens the hips pin (0..1 of the hit's unpin amount).")]
        [Range(0, 1)] public float legHitUnpinsHips = 0.7f;
        [Tooltip("Share of the body's weight the hips pin holds up in advance, so the body does not sag below the animation. " +
                 "0 for characters whose legs carry them; 1 for stubby or legless characters.")]
        [Range(0, 1)] public float hipsGravityCompensation = 0f;
        [Tooltip("Largest angular acceleration a rotation pin may apply (rad/s²).")]
        [Min(0)] public float maxPinAngularAcceleration = 600f;

        [Tooltip("Core balance: an implicit joint drive turns the hips to the animated orientation with the inertia of the whole " +
                 "body, so the trunk stays upright when the feet grip the ground and the pins pull the hips. 0 = per-body pins only.")]
        [Range(0, 1)] public float balance = 1f;
        [Tooltip("Upper bound for the balance compensation factor.")]
        [Min(1)] public float maxBalanceCompensation = 100f;

        [Header("Body groups")]
        public GroupSettings[] groups = DefaultGroups();
        public List<BoneOverride> boneOverrides = new List<BoneOverride>();

        [Header("Physics")]
        [Min(1)] public int solverIterations = 12;
        [Min(1)] public int solverVelocityIterations = 6;
        [Min(0)] public float maxAngularVelocity = 20f;
        [Tooltip("Caps how fast overlapping parts are pushed apart (m/s).")]
        [Min(0)] public float maxDepenetrationVelocity = 3f;
        [Tooltip("Every body gets at least the inertia of its mass at this fraction of the character's height, so light " +
                 "hands and feet are not twisted around by contact friction and keep the solver calm. 0 = physical inertia.")]
        [Range(0, 0.3f)] public float minInertiaRadius = 0.04f;
        public RigidbodyInterpolation interpolation = RigidbodyInterpolation.Interpolate;
        [Tooltip("Ignore collisions between all parts of the same ragdoll (jointed pairs never collide).")]
        public bool ignoreSelfCollisions = true;
        [Tooltip("Set the target Animator to update with physics so the pose and the bodies stay in step.")]
        public bool forceAnimatePhysics = true;
        [Tooltip("Pose only the root of the visible skeleton while none of its renderers is visible (like Animator culling).")]
        public bool cullInvisibleMapping = true;
        [Tooltip("Friction of body parts without a physics material.")]
        [Min(0)] public float bodyFriction = 0.6f;
        [Tooltip("Friction of feet without a physics material.")]
        [Min(0)] public float footFriction = 1.0f;
        [Tooltip("Let a standing foot that is far from its animated position slide back under the body (there is no stepping logic).")]
        public bool footSlip = true;
        [Tooltip("A foot farther than this (m, horizontally) from its animated position, or any foot while getting up, " +
                 "slides with low friction and full pin so the stance can recover.")]
        [Min(0)] public float footSlipDistance = 0.12f;
        [Min(0)] public float footSlipFriction = 0.05f;
        [Tooltip("Feet only slip while the animated hips move slower than this (m/s): a standing stance, not running or braking.")]
        [Min(0)] public float footSlipMaxSpeed = 0.5f;
        [Tooltip("An animated bone moving farther than this in one physics step counts as a teleport (no velocity feed-forward).")]
        [Min(0)] public float teleportDistance = 1.5f;

        [Header("Hit reactions")]
        [Tooltip("Layers whose collisions count as hits.")]
        public LayerMask impactLayers = ~0;
        [Tooltip("Ignore contacts with static or kinematic ground (contact normal mostly vertical): footsteps, landing, " +
                 "a toe scuffing the floor. Walls and moving objects still count.")]
        public bool ignoreSupportContacts = true;
        [Tooltip("Speed change of the hit body part (m/s) below which a hit has no effect.")]
        [Min(0)] public float hitDeadZone = 1f;
        [Tooltip("Speed change (m/s) above the dead zone that fully unpins the hit part.")]
        [Min(0.01f)] public float hitResistance = 6f;
        [Tooltip("Share of a hit passed on to each neighbouring part, per joint away from the hit.")]
        [Range(0, 1)] public float unpinFalloff = 0.5f;
        [Tooltip("How much a hit weakens muscles relative to pins.")]
        [Range(0, 1)] public float hitMuscleLoss = 0.3f;
        [Tooltip("Rate (per second) at which hit parts regain their pins and muscles.")]
        [Min(0)] public float regainRate = 0.8f;

        [Header("Balance")]
        [Tooltip("Speed change of the whole body (m/s) from one hit that makes the character stagger.")]
        [Min(0)] public float staggerSpeed = 0.4f;
        [Tooltip("Speed change of the whole body (m/s) from one hit that knocks the character down.")]
        [Min(0)] public float knockDownSpeed = 1.6f;
        [Tooltip("Hips distance from the animated hips (m) that counts as losing balance.")]
        [Min(0)] public float knockOutDistance = 0.6f;
        [Tooltip("Seconds the hips must stay too far or too tilted before it counts as losing balance (ignores short spikes).")]
        [Min(0)] public float knockOutTime = 0.2f;
        [Tooltip("A stagger ends once the hips are back within this distance (m).")]
        [Min(0)] public float recoverDistance = 0.25f;
        [Tooltip("Hips angle away from the animated hips (deg) that counts as losing balance.")]
        [Range(0, 180)] public float fallAngle = 60f;
        [Min(0)] public float staggerDuration = 0.7f;
        [Range(0, 1)] public float staggerPinWeight = 0.6f;
        [Tooltip("While staggering, the animated character is moved towards where the body went at this rate (1/s), so " +
                 "it steps after the body (a stumble) instead of pulling the body back.")]
        [Min(0)] public float staggerFollowRate = 5f;
        [Tooltip("Optional Animator states on the target played when staggering, picked by where the hit came from " +
                 "(the way the body was pushed, relative to the character).")]
        public string staggerFromFrontState = "";
        public string staggerFromBackState = "";
        public string staggerFromLeftState = "";
        public string staggerFromRightState = "";
        [Range(0, 1)] public float staggerMuscleWeight = 0.8f;
        [Tooltip("Muscle strength while fallen. Low values let gravity fold the body; some tone keeps limbs from flailing.")]
        [Range(0, 1)] public float fallenMuscleWeight = 0.08f;
        [Tooltip("Seconds for a full weight change when entering stagger or fall.")]
        [Min(0.01f)] public float weightBlendTime = 0.15f;

        [Header("Get up")]
        public bool autoGetUp = true;
        [Min(0)] public float minFallenTime = 1.2f;
        [Min(0)] public float maxFallenTime = 6f;
        [Tooltip("Hips speed (m/s) below which a fallen character is settling.")]
        [Min(0)] public float settledSpeed = 0.3f;
        [Tooltip("Seconds the hips must stay below Settled Speed.")]
        [Min(0)] public float settleTime = 0.4f;
        [Tooltip("Seconds to bring the muscles back before the pins start lifting.")]
        [Min(0)] public float getUpMuscleTime = 0.8f;
        [Tooltip("Seconds over which the pins (and their acceleration limit) blend back to full.")]
        [Min(0.01f)] public float getUpDuration = 1.8f;
        public AnimationCurve getUpCurve = AnimationCurve.EaseInOut(0, 0, 1, 1);
        [Tooltip("While getting up, raise every group's pins towards full (1) so the whole body is lifted into the pose, not only the hips.")]
        [Range(0, 1)] public float getUpAssist = 1f;
        [Tooltip("Pin acceleration limit while getting up (in g). A little above 1 g lifts the body slowly instead of launching it.")]
        [Min(0)] public float getUpMaxAcceleration = 1.4f;
        [Tooltip("Extra seconds allowed after the blend for the body to reach the pose before it counts as standing.")]
        [Min(0)] public float getUpTimeout = 2f;
        [Tooltip("After this many get-ups in a row that time out without reaching the pose (the body is blocked or wedged), " +
                 "the next one moves the body straight onto the pose instead. 0 = never.")]
        [Min(0)] public int teleportAfterFailedGetUps = 2;
        [Tooltip("Seconds over which the get-up assist hands back to the group pin weights.")]
        [Min(0.01f)] public float getUpAssistFade = 0.6f;
        [Tooltip("With a get-up clip, seconds over which the pins and muscles come back to full. The clip starts in the " +
                 "pose the body lies in, so the body follows it from the start rather than being lifted.")]
        [Min(0.01f)] public float getUpClipBlend = 0.3f;
        [Tooltip("Optional Animator state on the target played when getting up face down (needs a get-up clip).")]
        public string getUpProneState = "";
        [Tooltip("Optional Animator state on the target played when getting up face up.")]
        public string getUpSupineState = "";
        [Tooltip("Raycast mask used to put the animated target back on the ground when getting up.")]
        public LayerMask groundLayers = ~0;

        public static GroupSettings[] DefaultGroups() => new[]
        {
            // Only the hips are held in world space (the "hand of god"); everything else follows through its
            // joints. The trunk, head and arms are softer and under-damped so they sway, the legs are stiff.
            new GroupSettings(BodyGroup.Hips, 1f, 1f, 1f, 1f, 1f),
            new GroupSettings(BodyGroup.Spine, 1f, 0.5f, 0.5f, 0f, 0f),
            new GroupSettings(BodyGroup.Head, 1f, 0.5f, 0.5f, 0f, 0f),
            new GroupSettings(BodyGroup.Arm, 1f, 0.7f, 0.6f, 0f, 0f),
            new GroupSettings(BodyGroup.Hand, 1f, 0.7f, 0.7f, 0f, 0f),
            new GroupSettings(BodyGroup.Leg, 1f, 1f, 1f, 0f, 0f),
            new GroupSettings(BodyGroup.Foot, 1f, 1f, 1f, 0f, 0f),
        };

        /// <summary>Settings of a body group (defaults if the group is missing from <see cref="groups"/>).</summary>
        public GroupSettings Group(BodyGroup group)
        {
            if (groups != null)
                foreach (var g in groups)
                    if (g.group == group) return g;
            foreach (var g in DefaultGroups())
                if (g.group == group) return g;
            return new GroupSettings(group, 1f, 1f, 1f, 0f, 0f);
        }

        public float MuscleMultiplier(RagdollBone bone)
        {
            float m = Group(bone.group).muscle;
            foreach (var o in boneOverrides) if (o != null && o.Matches(bone)) m *= o.muscleMultiplier;
            return m;
        }

        public float PinMultiplier(RagdollBone bone)
        {
            float m = 1f;
            foreach (var o in boneOverrides) if (o != null && o.Matches(bone)) m *= o.pinMultiplier;
            return m;
        }

        /// <summary>True when the hips are pulled to the animated position (needed for balance checks and getting up).</summary>
        public bool PinsHipsPosition => Group(BodyGroup.Hips).pinPosition > 0f && pinFrequency > 0f && maxPinAcceleration > 0f;

        /// <summary>True when the hips are turned to the animated orientation.</summary>
        public bool PinsHipsRotation => Group(BodyGroup.Hips).pinRotation > 0f && pinFrequency > 0f && maxPinAngularAcceleration > 0f;

        void OnValidate()
        {
            if (groups == null || groups.Length == 0) groups = DefaultGroups();
        }

        /// <summary>A profile with default values, used when none is assigned.</summary>
        public static ActiveRagdollProfile CreateDefault()
        {
            var p = CreateInstance<ActiveRagdollProfile>();
            p.name = "Default Active Ragdoll Profile (runtime)";
            p.hideFlags = HideFlags.DontSave;
            return p;
        }
    }
}
