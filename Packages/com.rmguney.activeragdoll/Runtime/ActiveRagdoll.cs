using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Serialization;
#if UNITY_6000_0_OR_NEWER
using PhysicsMat = UnityEngine.PhysicsMaterial;
using PhysicsMatCombine = UnityEngine.PhysicsMaterialCombine;
#else
using PhysicsMat = UnityEngine.PhysicMaterial;
using PhysicsMatCombine = UnityEngine.PhysicMaterialCombine;
#endif

namespace ActiveRagdolls
{
    /// <summary>
    /// Makes a physical ragdoll follow an animated copy of the same skeleton (animation-driven physics).
    /// <para>
    /// Every physics step, after the animated pose is read:
    /// <list type="bullet">
    /// <item><b>Muscles:</b> each joint is driven towards the animated local rotation with an
    /// acceleration-based slerp drive (frequency and damping ratio from the profile, scaled by the inertia of
    /// the limb chain it moves), plus the animated joint velocity as feed-forward.</item>
    /// <item><b>Pins:</b> each body is pulled towards its animated world pose by a stable-PD acceleration
    /// capped in g, weighted per body group. Gravity always acts; the pins only correct the error, so a hit
    /// or a missing support wins once it exceeds the cap.</item>
    /// <item><b>Behaviour:</b> hits unpin the hit part and its neighbours, which then regain strength;
    /// large hits or losing the animated pose make the character fall, go limp and get up again.</item>
    /// </list>
    /// After rendering interpolation, the visible skeleton is posed from the bodies (simulated bones) and
    /// from the animation (all other bones), blended by <see cref="MappingWeight"/>.
    /// </para>
    /// Typical hierarchy (made by <see cref="RagdollBuilder"/>): <c>Character / Target (Animator, moved by gameplay)</c>,
    /// <c>Character / Visual (skinned mesh)</c> and <c>Character / Ragdoll (rigidbodies + ConfigurableJoints)</c>.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(100)]
    [AddComponentMenu("Active Ragdolls/Active Ragdoll")]
    public class ActiveRagdoll : MonoBehaviour
    {
        [Tooltip("Root of the animated hierarchy the ragdoll follows.")]
        [SerializeField] Transform target;
        [Tooltip("Optional Animator on the target. Used for humanoid bone roles, update mode and get-up states.")]
        [SerializeField] Animator targetAnimator;
        [Tooltip("Object that gameplay moves (e.g. the one with the CharacterController). Moved under the body when getting up. Defaults to Target.")]
        [SerializeField] Transform targetMover;
        [Tooltip("Root of the simulated bodies (rigidbodies and joints).")]
        [SerializeField] Transform physicalRoot;
        [Tooltip("Root of the visible skeleton posed from the bodies. Empty when the bodies are the visible bones.")]
        [SerializeField] Transform visualRoot;
        [Tooltip("Tuning. A default profile is created at runtime when empty.")]
        [SerializeField] ActiveRagdollProfile profile;
        [SerializeField] List<RagdollBone> bones = new List<RagdollBone>();

        [Tooltip("Global muscle strength (0 = limp, 1 = full).")]
        [SerializeField, Range(0, 1)] float muscleWeight = 1f;
        [Tooltip("Global pin strength (0 = no world-space pull towards the animation).")]
        [FormerlySerializedAs("anchorWeight")]
        [SerializeField, Range(0, 1)] float pinWeight = 1f;
        [Tooltip("How much the visible skeleton shows the simulation (1) instead of the animation (0).")]
        [SerializeField, Range(0, 1)] float mappingWeight = 1f;
        [Tooltip("Hide the animated target's renderers at runtime.")]
        [SerializeField] bool hideTargetRenderers = true;

        [Tooltip("Invoked with the new state.")]
        public UnityEvent<RagdollState> onStateChanged = new UnityEvent<RagdollState>();

        /// <summary>Raised as (previous, current) whenever the state changes.</summary>
        public event Action<RagdollState, RagdollState> StateChanged;
        /// <summary>Raised for every hit (on the impact layers, not support contacts) with its impulse magnitude (N·s).</summary>
        public event Action<RagdollBone, float> Impact;

        struct MapEntry
        {
            public Transform visual, target;
            public int bone;
        }

        RagdollState state = RagdollState.Following;
        float stateTime, settleTimer;
        float stateMuscle = 1f, statePin = 1f, pinCapScale = 1f, pinAssist;
        float getUpFromMuscle, getUpClipLength, recentLegImpulse;
        int getUpClipHash;
        bool getUpRealigned;
        Vector3 standingHipsLocal = new Vector3(0f, 1f, 0f), getUpRealign;
        bool initialized, hasPreviousTargets;
        int rootIndex = -1;
        float totalMass;
        Vector3 rootForwardLocal = Vector3.forward;
        ActiveRagdollProfile runtimeProfile;
        PhysicsMat bodyMaterial, footMaterial, slipMaterial;
        readonly List<(RagdollBone bone, Collider[] colliders)> feet = new List<(RagdollBone, Collider[])>();
        bool[] footSlipping = Array.Empty<bool>();
        FootContact[] footContacts = Array.Empty<FootContact>();
        float[] footSupport = Array.Empty<float>();
        float lostTimer;
        Rigidbody balanceAnchor;
        ConfigurableJoint balanceJoint;
        float appliedBalanceSpring = -1f, appliedBalanceDamper = -1f;
        readonly HashSet<Collider> ownColliders = new HashSet<Collider>();
        readonly List<MapEntry> mapping = new List<MapEntry>();
        Renderer[] visualRenderers = Array.Empty<Renderer>();
        List<int>[] neighbours = Array.Empty<List<int>>();
        readonly Queue<(int bone, int hops)> unpinQueue = new Queue<(int, int)>();
        bool[] unpinVisited = Array.Empty<bool>();
        int[] childrenFirst = Array.Empty<int>();
        const float HitWindow = 0.03f;
        float recentImpulse;
        int failedGetUps;
        bool staggerClipPending;
        int staggerClipHash;
        float staggerClipLength;
        float unsupportedTime, supportFactor = 1f;
        CharacterController cachedMoverController;
        Transform cachedMoverControllerOf;
        float[] subtreeMass = Array.Empty<float>();
        Vector3[] subtreeMoment = Array.Empty<Vector3>();

        public RagdollState State => state;
        public float StateTime => stateTime;
        public IReadOnlyList<RagdollBone> Bones => bones;
        public RagdollBone RootBone => rootIndex >= 0 && rootIndex < bones.Count ? bones[rootIndex] : null;
        public Transform Target { get => target; set => target = value; }
        public Animator TargetAnimator { get => targetAnimator; set => targetAnimator = value; }
        public Transform TargetMover { get => targetMover != null ? targetMover : target; set => targetMover = value; }
        public Transform PhysicalRoot { get => physicalRoot; set => physicalRoot = value; }
        public Transform VisualRoot { get => visualRoot; set => visualRoot = value; }
        public bool IsInitialized => initialized;

        /// <summary>True while gameplay should drive the target (not fallen or getting up).</summary>
        public bool CanMove => state == RagdollState.Following || state == RagdollState.Staggering;

        public ActiveRagdollProfile Profile
        {
            get
            {
                if (profile != null) return profile;
                if (runtimeProfile == null) runtimeProfile = ActiveRagdollProfile.CreateDefault();
                return runtimeProfile;
            }
            set => profile = value;
        }

        public float MuscleWeight { get => muscleWeight; set => muscleWeight = Mathf.Clamp01(value); }
        public float PinWeight { get => pinWeight; set => pinWeight = Mathf.Clamp01(value); }
        public float MappingWeight { get => mappingWeight; set => mappingWeight = Mathf.Clamp01(value); }

        /// <summary>Muscle multiplier currently applied by the state machine (0..1).</summary>
        public float StateMuscleWeight => stateMuscle;
        /// <summary>Pin multiplier currently applied by the state machine (0..1).</summary>
        public float StatePinWeight => statePin;

        /// <summary>Distance (m) between the physical hips and the animated hips.</summary>
        public float PoseDistance { get; private set; }
        /// <summary>Horizontal part of <see cref="PoseDistance"/> (m). Balance checks use it, so jumps and drops do not count.</summary>
        public float PoseHorizontalDistance { get; private set; }
        /// <summary>The collider of the most recent hit reported by <see cref="Impact"/>.</summary>
        public Collider LastHitCollider { get; private set; }
        /// <summary>Angle (deg) between the physical hips and the animated hips.</summary>
        public float PoseAngle { get; private set; }
        /// <summary>Total mass of all body parts (kg).</summary>
        public float TotalMass => totalMass;

        /// <summary>True when the pins hold the hips at the animated position (balance checks and getting up need it).</summary>
        public bool HoldsPosition => pinWeight > 0f && Profile.PinsHipsPosition;
        /// <summary>True when the pins turn the hips to the animated orientation.</summary>
        public bool HoldsRotation => pinWeight > 0f && Profile.PinsHipsRotation;

        /// <summary>World centre of mass of all body parts.</summary>
        public Vector3 CenterOfMass
        {
            get
            {
                Vector3 sum = Vector3.zero;
                float m = 0f;
                foreach (var b in bones)
                {
                    if (b == null || b.body == null) continue;
                    sum += b.body.worldCenterOfMass * b.body.mass;
                    m += b.body.mass;
                }
                return m > 0f ? sum / m : transform.position;
            }
        }

        public bool TryGetBone(HumanBodyBones humanBone, out RagdollBone bone)
        {
            foreach (var b in bones)
                if (b != null && b.humanBone == humanBone) { bone = b; return true; }
            bone = null;
            return false;
        }

        /// <summary>
        /// The body that simulates a humanoid bone: its own, or else that of the nearest simulated bone above it
        /// (e.g. the hips for a chest on a character built with a single trunk body).
        /// </summary>
        public bool TryGetBodyFor(HumanBodyBones humanBone, out RagdollBone bone)
        {
            for (var hb = humanBone; hb >= 0 && hb < HumanBodyBones.LastBone; hb = (HumanBodyBones)HumanTrait.GetParentBone((int)hb))
                if (TryGetBone(hb, out bone)) return true;
            bone = RootBone;
            return bone != null;
        }

        public bool TryGetBone(Rigidbody body, out RagdollBone bone)
        {
            foreach (var b in bones)
                if (b != null && b.body == body) { bone = b; return true; }
            bone = null;
            return false;
        }

        public bool TryGetBone(Collider collider, out RagdollBone bone)
        {
            bone = null;
            return collider != null && collider.attachedRigidbody != null && TryGetBone(collider.attachedRigidbody, out bone);
        }

        /// <summary>Sets the muscle strength of one humanoid bone (0..1).</summary>
        public void SetBoneMuscle(HumanBodyBones humanBone, float value)
        {
            if (TryGetBone(humanBone, out var b)) b.muscle = Mathf.Clamp01(value);
        }

        /// <summary>Sets the pin strength of one humanoid bone (0..1).</summary>
        public void SetBonePin(HumanBodyBones humanBone, float value)
        {
            if (TryGetBone(humanBone, out var b)) b.pin = Mathf.Clamp01(value);
        }

        /// <summary>Adds an impulse (N·s) to a body part and lets the character react to it like a hit.</summary>
        public void ApplyImpulse(HumanBodyBones humanBone, Vector3 impulse, Vector3? worldPoint = null)
        {
            if (TryGetBodyFor(humanBone, out var b)) ApplyImpulse(b, impulse, worldPoint);
        }

        public void ApplyImpulse(RagdollBone bone, Vector3 impulse, Vector3? worldPoint = null)
        {
            if (bone == null || bone.body == null) return;
            if (worldPoint.HasValue) bone.body.AddForceAtPosition(impulse, worldPoint.Value, ForceMode.Impulse);
            else bone.body.AddForce(impulse, ForceMode.Impulse);
            ReactToHit(bone, impulse.magnitude);
        }

        /// <summary>
        /// Changes the velocity of every body part at once (no hit reaction), e.g. to launch the body together with a
        /// jumping animated character so it flies the same ballistic arc.
        /// </summary>
        public void AddVelocity(Vector3 velocityChange)
        {
            foreach (var b in bones)
                if (b != null && b.body != null) b.body.AddForce(velocityChange, ForceMode.VelocityChange);
        }

        /// <summary>Weakens the pins for a moment; ignored unless following.</summary>
        public void Stagger()
        {
            if (state == RagdollState.Following)
            {
                SetState(RagdollState.Staggering);
                staggerClipHash = 0;
                staggerClipLength = 0f;
                staggerClipPending = true;
            }
            else if (state == RagdollState.Staggering && (staggerClipHash == 0 || stateTime > staggerClipLength * 0.6f))
            {
                // A new hit late in a reaction starts another; early on, the reaction already playing carries on.
                stateTime = 0f;
                staggerClipHash = 0;
                staggerClipLength = 0f;
                staggerClipPending = true;
            }
        }

        void PlayStaggerClip(ActiveRagdollProfile prof)
        {
            var root = RootBone;
            var mover = TargetMover;
            if (targetAnimator == null || root == null || mover == null) return;
            // React the way the body is falling: its capture point relative to its feet. Legs knocked back make the
            // body fall forward, so that reads as a hit from behind.
            Vector3 com = Vector3.zero, vel = Vector3.zero, feetMid = Vector3.zero;
            foreach (var b in bones)
                if (b != null && b.IsValid) { com += b.body.worldCenterOfMass * b.body.mass; vel += b.body.GetVelocity() * b.body.mass; }
            if (feet.Count == 0 || totalMass <= 0f) return;
            foreach (var f in feet) feetMid += f.bone.body.position;
            feetMid /= feet.Count;
            com /= totalMass; vel /= totalMass;
            float g = Physics.gravity.y > -0.01f ? 9.81f : -Physics.gravity.y;
            Vector3 push = Capture(com, vel, mover.position.y, g) - new Vector3(feetMid.x, 0f, feetMid.z);
            if (push.sqrMagnitude < 0.03f * 0.03f) return;
            push.Normalize();
            float ahead = Vector3.Dot(push, mover.forward);
            string clip = ahead < -0.7f ? prof.staggerFromFrontState
                        : ahead > 0.7f ? prof.staggerFromBackState
                        : Vector3.Dot(push, mover.right) > 0f ? prof.staggerFromLeftState : prof.staggerFromRightState;
            if (!string.IsNullOrEmpty(clip) && targetAnimator.HasState(0, Animator.StringToHash(clip)))
            {
                targetAnimator.CrossFadeInFixedTime(clip, 0.1f);
                staggerClipHash = Animator.StringToHash(clip);
            }
        }

        void FollowBody(ActiveRagdollProfile prof, float dt)
        {
            var root = RootBone;
            var mover = TargetMover;
            if (root == null || mover == null || prof.staggerFollowRate <= 0f) return;
            Vector3 d = Vector3.ProjectOnPlane(root.body.position - root.targetPosition, Vector3.up) * Mathf.Min(1f, prof.staggerFollowRate * dt);
            var cc = MoverController();
            // A little down keeps a grounded controller grounded, so the animation does not switch to falling.
            if (cc != null && cc.enabled) cc.Move(cc.isGrounded ? d + Vector3.down * 0.02f : d);
            else mover.position += d;
        }

        /// <summary>Turns the pins off and makes the body nearly limp.</summary>
        public void Fall()
        {
            if (state == RagdollState.Fallen) return;
            settleTimer = 0f;
            SetState(RagdollState.Fallen);
        }

        /// <summary>
        /// Moves the animated target under the fallen body, facing the way the body can stand up, then blends
        /// the muscles and pins back to full (or plays the profile's get-up state if the Animator has one).
        /// </summary>
        public void GetUp()
        {
            if (state != RagdollState.Fallen) return;
            var p = Profile;
            // Still upright (knocked out but never went down): just take the pose back.
            if (HoldsPosition && PoseDistance <= p.recoverDistance && PoseAngle <= p.fallAngle * 0.5f)
            {
                SetState(RagdollState.Following);
                return;
            }
            if (p.teleportAfterFailedGetUps > 0 && failedGetUps >= p.teleportAfterFailedGetUps)
            {
                // Get-ups keep failing (something blocks the body): stand it up on the spot rather than loop forever.
                SnapTargetToBody();
                if (targetAnimator != null) targetAnimator.Update(0f);
                failedGetUps = 0;
                TeleportToTarget();
                return;
            }
            bool faceUp = LiesFaceUp();
            string clip = faceUp ? p.getUpSupineState : p.getUpProneState;
            getUpClipLength = 0f;
            if (targetAnimator != null && !string.IsNullOrEmpty(clip) && targetAnimator.HasState(0, Animator.StringToHash(clip)))
            {
                // Pose the target on the clip's first frame before placing it, so it lies where the body lies.
                targetAnimator.Play(clip, 0, 0f);
                targetAnimator.Update(0f);
                getUpClipLength = targetAnimator.GetCurrentAnimatorStateInfo(0).length;
                getUpClipHash = Animator.StringToHash(clip);
                getUpRealigned = false;
            }
            SnapTargetToBody();
            if (getUpClipLength > 0f) targetAnimator.Update(0f);
            foreach (var b in bones)
            {
                if (b == null) continue;
                b.pinState = 1f;
                b.muscleState = 1f;
                if (b.body != null) b.getUpFrom = b.body.position;
            }
            getUpFromMuscle = stateMuscle;
            statePin = 0f;
            pinCapScale = 0f;
            SetState(RagdollState.GettingUp);
        }

        /// <summary>
        /// Moves every body to the animated pose at once and stands the character up, e.g. after moving the target
        /// for a respawn. Pins and muscles start at full strength.
        /// </summary>
        public void TeleportToTarget()
        {
            if (!initialized) return;
            foreach (var b in bones)
            {
                if (b == null || !b.IsValid) continue;
                var t = b.target;
                Quaternion q = t.rotation * b.targetToBodyRotation;
                Vector3 p = t.position + t.rotation * b.targetToBodyPosition;
                b.body.transform.SetPositionAndRotation(p, q);
                b.body.position = p;
                b.body.rotation = q;
                b.body.SetVelocity(Vector3.zero);
                b.body.angularVelocity = Vector3.zero;
                b.pinState = b.muscleState = 1f;
            }
            var root = RootBone;
            if (balanceAnchor != null && root != null)
            {
                balanceAnchor.transform.SetPositionAndRotation(root.body.position, root.body.rotation);
                balanceAnchor.position = root.body.position;
                balanceAnchor.rotation = root.body.rotation;
            }
            hasPreviousTargets = false;
            stateMuscle = statePin = pinCapScale = 1f;
            pinAssist = 0f;
            lostTimer = settleTimer = 0f;
            unsupportedTime = 0f;
            supportFactor = 1f;
            SetState(RagdollState.Following);
        }

        /// <summary>
        /// Fills Target, Target Animator, Physical Root and Visual Root from the children when they are empty.
        /// The physical root is the child holding ConfigurableJoints, the visual root a child with skinned meshes
        /// and no rigidbodies, and the target the remaining child with an Animator.
        /// </summary>
        public void AutoDetect()
        {
            if (physicalRoot == null)
            {
                foreach (Transform child in transform)
                    if (child.GetComponentInChildren<ConfigurableJoint>(true) != null) { physicalRoot = child; break; }
                if (physicalRoot == null && GetComponentInChildren<ConfigurableJoint>(true) != null) physicalRoot = transform;
            }
            if (target == null)
            {
                foreach (var anim in GetComponentsInChildren<Animator>(true))
                {
                    if (physicalRoot != null && physicalRoot != transform && anim.transform.IsChildOf(physicalRoot)) continue;
                    if (visualRoot != null && anim.transform.IsChildOf(visualRoot)) continue;
                    target = anim.transform;
                    break;
                }
            }
            if (visualRoot == null && physicalRoot != null && physicalRoot != transform)
            {
                foreach (Transform child in transform)
                {
                    if (child == physicalRoot || child == target) continue;
                    if (child.GetComponentInChildren<Rigidbody>(true) != null) continue;
                    if (child.GetComponentInChildren<Animator>(true) != null) continue;
                    if (child.GetComponentInChildren<SkinnedMeshRenderer>(true) == null) continue;
                    visualRoot = child;
                    break;
                }
            }
            if (target == null)
                foreach (Transform child in transform)
                    if (child != physicalRoot && child != visualRoot) { target = child; break; }
            if (targetAnimator == null && target != null) targetAnimator = target.GetComponent<Animator>();
        }

        /// <summary>
        /// Rebuilds <see cref="Bones"/>: one entry per rigidbody under the physical root, paired by name (ignoring
        /// any "prefix:" part) with the animated bone and, if there is a visual root, the visible bone.
        /// Returns a list of problems found.
        /// </summary>
        public List<string> AutoMap()
        {
            var problems = new List<string>();
            AutoDetect();
            if (physicalRoot == null) { problems.Add("No physical root (no ConfigurableJoint found in children)."); return problems; }
            if (target == null) { problems.Add("No animated target found."); return problems; }

            var previous = new Dictionary<Rigidbody, (float muscle, float pin, BodyGroup group, bool grouped)>();
            foreach (var b in bones)
                if (b != null && b.body != null) previous[b.body] = (b.muscle, b.pin, b.group, b.humanBone == HumanBodyBones.LastBone);

            var targetLookup = new NameLookup(target);
            var visualLookup = visualRoot != null ? new NameLookup(visualRoot) : null;

            var humanOf = new Dictionary<Transform, HumanBodyBones>();
            if (targetAnimator != null && targetAnimator.isHuman)
            {
                for (int i = 0; i < (int)HumanBodyBones.LastBone; i++)
                {
                    var t = targetAnimator.GetBoneTransform((HumanBodyBones)i);
                    if (t != null && !humanOf.ContainsKey(t)) humanOf[t] = (HumanBodyBones)i;
                }
            }

            Transform FindTarget(Transform physical)
            {
                if (physical == null) return null;
                if (physical == physicalRoot && visualRoot == null && physical.GetComponent<Rigidbody>() != null) return target;
                return targetLookup.Find(physical.name);
            }

            bones.Clear();
            foreach (var body in physicalRoot.GetComponentsInChildren<Rigidbody>(true))
            {
                var bone = new RagdollBone
                {
                    name = body.name,
                    body = body,
                    joint = body.GetComponent<ConfigurableJoint>(),
                    target = FindTarget(body.transform),
                    visual = visualLookup?.Find(body.name),
                };
                if (bone.target == null) problems.Add($"No animated bone named like '{body.name}'.");
                else if (humanOf.TryGetValue(bone.target, out var hb)) bone.humanBone = hb;
                bone.group = RagdollBone.GroupOf(bone.humanBone);
                if (previous.TryGetValue(body, out var prev))
                {
                    bone.muscle = prev.muscle;
                    bone.pin = prev.pin;
                    if (bone.humanBone == HumanBodyBones.LastBone) bone.group = prev.group;
                }
                if (visualRoot != null && bone.visual == null) problems.Add($"No visible bone named like '{body.name}' under {visualRoot.name}.");

                var parent = bone.PhysicalParent;
                if (parent != null && parent.IsChildOf(physicalRoot))
                {
                    bone.targetParent = FindTarget(parent);
                    if (bone.targetParent == null) problems.Add($"No animated bone for '{parent.name}' (connected body of '{body.name}').");
                }
                bones.Add(bone);
            }

            // A leg without a foot body (e.g. a stubby character whose foot bone has no skin) stands on its lowest body.
            var parents = new HashSet<Transform>();
            foreach (var b in bones) if (b.PhysicalParent != null) parents.Add(b.PhysicalParent);
            foreach (var b in bones)
                if (b.group == BodyGroup.Leg && b.humanBone != HumanBodyBones.LastBone && b.body != null && !parents.Contains(b.body.transform))
                    b.group = BodyGroup.Foot;

            FindRoot();
            if (rootIndex < 0) problems.Add("Could not determine the root (hips) body.");
            if (initialized && Application.isPlaying)
            {
                // Remapped while running: rebuild the runtime state for the new bone list.
                initialized = false;
                Initialize();
            }
            return problems;
        }

        /// <summary>Checks the setup and returns human-readable problems (empty when fine).</summary>
        public List<string> Validate()
        {
            var problems = new List<string>();
            if (target == null) problems.Add("Target is not set.");
            if (physicalRoot == null) problems.Add("Physical Root is not set.");
            if (bones.Count == 0) problems.Add("No bones mapped. Use Auto Map.");
            int roots = 0;
            for (int i = 0; i < bones.Count; i++)
            {
                var b = bones[i];
                if (b == null) { problems.Add($"Bone {i} is empty."); continue; }
                if (!b.IsValid) problems.Add($"Bone '{b.name}' is missing its rigidbody or animated bone.");
                if (b.joint != null && b.joint.configuredInWorldSpace) problems.Add($"Joint on '{b.name}' is configured in world space; local space is required.");
                if (IsRootCandidate(b)) roots++;
                else if (b.targetParent == null) problems.Add($"Bone '{b.name}' has no animated counterpart for its connected body.");
                if (b.target != null && target != null && !b.target.IsChildOf(target)) problems.Add($"Target of '{b.name}' is outside the target hierarchy.");
                if (b.body != null && physicalRoot != null && !b.body.transform.IsChildOf(physicalRoot)) problems.Add($"'{b.name}' is outside the physical root.");
                if (b.visual != null && visualRoot != null && !b.visual.IsChildOf(visualRoot)) problems.Add($"Visible bone of '{b.name}' is outside the visual root.");
            }
            if (bones.Count > 0 && roots != 1) problems.Add($"Expected exactly one root body (no joint to another ragdoll part), found {roots}.");
            if (physicalRoot != null && target != null && (physicalRoot.IsChildOf(target) || target.IsChildOf(physicalRoot)))
                problems.Add("Target and Physical Root must be separate hierarchies.");
            if (visualRoot != null && target != null && (visualRoot.IsChildOf(target) || target.IsChildOf(visualRoot)))
                problems.Add("Target and Visual Root must be separate hierarchies.");
            return problems;
        }

        /// <summary>Name lookup that ignores a "prefix:" part, spaces and case as a fallback.</summary>
        class NameLookup
        {
            readonly Dictionary<string, Transform> exact = new Dictionary<string, Transform>();
            readonly Dictionary<string, Transform> loose = new Dictionary<string, Transform>();

            public NameLookup(Transform root)
            {
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                {
                    if (!exact.ContainsKey(t.name)) exact[t.name] = t;
                    string k = LooseKey(t.name);
                    if (!loose.ContainsKey(k)) loose[k] = t;
                }
            }

            public Transform Find(string name)
            {
                if (exact.TryGetValue(name, out var t)) return t;
                return loose.TryGetValue(LooseKey(name), out t) ? t : null;
            }
        }

        static string LooseKey(string name)
        {
            int i = name.LastIndexOf(':');
            return (i >= 0 ? name.Substring(i + 1) : name).Replace(" ", "").ToLowerInvariant();
        }

        bool IsRootCandidate(RagdollBone b)
        {
            var parent = b.PhysicalParent;
            return b.joint == null || parent == null || physicalRoot == null || !parent.IsChildOf(physicalRoot) || !BoneOwns(parent);
        }

        bool BoneOwns(Transform t)
        {
            foreach (var b in bones) if (b != null && b.body != null && b.body.transform == t) return true;
            return false;
        }

        void FindRoot()
        {
            rootIndex = -1;
            for (int i = 0; i < bones.Count; i++)
                if (bones[i] != null && bones[i].humanBone == HumanBodyBones.Hips) { rootIndex = i; return; }
            for (int i = 0; i < bones.Count; i++)
                if (bones[i] != null && IsRootCandidate(bones[i])) { rootIndex = i; return; }
        }

        void Reset()
        {
            AutoDetect();
            if (physicalRoot != null && target != null) AutoMap();
        }

        void Awake()
        {
            Initialize();
        }

        /// <summary>Sets up bodies, joints, materials, contact relays and the visual mapping. Called from Awake.</summary>
        public void Initialize()
        {
            if (initialized) return;
            if (bones.Count == 0 || bones.Exists(b => b == null || !b.IsValid))
            {
                var problems = AutoMap();
                foreach (var p in problems) Debug.LogWarning($"[ActiveRagdoll] {name}: {p}", this);
            }
            else FindRoot();

            var root = RootBone;
            if (root == null || !root.IsValid)
            {
                Debug.LogError($"[ActiveRagdoll] {name}: no valid root body; disabled.", this);
                enabled = false;
                return;
            }

            var prof = Profile;
            SetUpColliders(prof);

            var indexOf = new Dictionary<Rigidbody, int>();
            for (int i = 0; i < bones.Count; i++)
                if (bones[i] != null && bones[i].body != null) indexOf[bones[i].body] = i;

            totalMass = 0f;
            for (int i = 0; i < bones.Count; i++)
            {
                var b = bones[i];
                if (b == null || !b.IsValid) continue;
                b.index = i;
                b.parent = b.joint != null && b.joint.connectedBody != null && indexOf.TryGetValue(b.joint.connectedBody, out int pi) ? pi : -1;
                totalMass += b.body.mass;

                var body = b.body;
                body.solverIterations = prof.solverIterations;
                body.solverVelocityIterations = prof.solverVelocityIterations;
                body.maxAngularVelocity = prof.maxAngularVelocity;
                body.maxDepenetrationVelocity = prof.maxDepenetrationVelocity;
                body.interpolation = prof.interpolation;
                body.isKinematic = false;
                body.useGravity = true;

                if (i == rootIndex && b.joint != null)
                {
                    // A joint on the root would tie the hips to the world; the pins hold the hips instead.
                    Destroy(b.joint);
                    b.joint = null;
                    b.parent = -1;
                }

                if (b.joint != null && b.parent >= 0)
                {
                    var j = b.joint;
                    j.configuredInWorldSpace = false;
                    j.rotationDriveMode = RotationDriveMode.Slerp;
                    j.enablePreprocessing = false;
                    b.jointFrame = JointMath.JointFrame(j);
                    b.jointStartLocal = Quaternion.Inverse(bones[b.parent].body.transform.rotation) * body.transform.rotation;
                }
                b.appliedSpring = b.appliedDamper = -1f;
                b.hasAppliedTarget = false;

                // Transforms, not Rigidbody poses: right after instantiation the physics pose may not be synced yet.
                var bt = body.transform;
                b.targetToBodyRotation = Quaternion.Inverse(b.target.rotation) * bt.rotation;
                b.targetToBodyPosition = Quaternion.Inverse(b.target.rotation) * (bt.position - b.target.position);
                if (b.visual != null)
                {
                    b.bodyToVisualRotation = Quaternion.Inverse(bt.rotation) * b.visual.rotation;
                    b.bodyToVisualPosition = Quaternion.Inverse(bt.rotation) * (b.visual.position - bt.position);
                }
                b.pinState = b.muscleState = 1f;

                var contact = body.GetComponent<BodyPartContact>();
                if (contact == null) contact = body.gameObject.AddComponent<BodyPartContact>();
                contact.owner = this;
                contact.bone = b;
            }

            var mover = TargetMover != null ? TargetMover : root.target;
            rootForwardLocal = Quaternion.Inverse(root.body.transform.rotation) * Vector3.ProjectOnPlane(mover.forward, Vector3.up).normalized;

            RaiseSmallInertias(prof);
            ComputeLoads(prof);
            BuildNeighbours();

            if (targetAnimator != null)
            {
                if (prof.forceAnimatePhysics)
                {
#if UNITY_6000_0_OR_NEWER
                    targetAnimator.updateMode = AnimatorUpdateMode.Fixed;
#else
                    targetAnimator.updateMode = AnimatorUpdateMode.AnimatePhysics;
#endif
                }
                if (hideTargetRenderers) targetAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            }
            if (hideTargetRenderers && target != null)
                foreach (var r in target.GetComponentsInChildren<Renderer>(true)) r.enabled = false;

            BuildMapping();
            CreateBalanceAnchor(root);
            hasPreviousTargets = false;
            initialized = true;
        }

        // A kinematic body that follows the animated hips; a rotation-only joint drive from it to the physical hips is
        // integrated implicitly by PhysX, so the whole-body balance gain cannot make the hips oscillate.
        void CreateBalanceAnchor(RagdollBone root)
        {
            var go = new GameObject("Balance Anchor (runtime)") { hideFlags = HideFlags.NotEditable };
            go.transform.SetParent(transform, false);
            go.transform.SetPositionAndRotation(root.body.transform.position, root.body.transform.rotation);
            balanceAnchor = go.AddComponent<Rigidbody>();
            balanceAnchor.isKinematic = true;
            balanceAnchor.useGravity = false;
            balanceAnchor.interpolation = RigidbodyInterpolation.None;
            balanceJoint = go.AddComponent<ConfigurableJoint>();
            balanceJoint.connectedBody = root.body;
            balanceJoint.autoConfigureConnectedAnchor = false;
            balanceJoint.anchor = Vector3.zero;
            balanceJoint.connectedAnchor = Vector3.zero;
            balanceJoint.configuredInWorldSpace = false;
            balanceJoint.enableCollision = false;
            balanceJoint.enablePreprocessing = false;
            balanceJoint.xMotion = balanceJoint.yMotion = balanceJoint.zMotion = ConfigurableJointMotion.Free;
            balanceJoint.angularXMotion = balanceJoint.angularYMotion = balanceJoint.angularZMotion = ConfigurableJointMotion.Free;
            balanceJoint.rotationDriveMode = RotationDriveMode.Slerp;
            balanceJoint.targetRotation = Quaternion.identity;
            balanceJoint.slerpDrive = JointMath.AccelerationDrive(0f, 0f, 0f);
            appliedBalanceSpring = appliedBalanceDamper = -1f;
        }

        void DriveBalance(ActiveRagdollProfile prof)
        {
            var root = RootBone;
            if (balanceJoint == null || root == null) return;
            float w = pinWeight * statePin * root.pin * root.pinState * prof.PinMultiplier(root) *
                      Mathf.Lerp(prof.Group(root.group).pinRotation, 1f, pinAssist) * prof.balance * supportFactor;
            if (w > 0f)
            {
                balanceAnchor.MovePosition(root.body.position);
                balanceAnchor.MoveRotation(root.targetRotation);
            }
            float omega = 2f * Mathf.PI * prof.pinFrequency;
            float load = root.balanceLoad;
            float spring = omega * omega * w * load;
            float damper = 2f * prof.pinDampingRatio * omega * Mathf.Sqrt(Mathf.Max(0f, w)) * load;
            if (Mathf.Abs(spring - appliedBalanceSpring) > 1e-3f * (1f + spring) || Mathf.Abs(damper - appliedBalanceDamper) > 1e-3f * (1f + damper))
            {
                Vector3 it = root.body.inertiaTensor;
                float maxTorque = prof.maxPinAngularAcceleration * pinCapScale * load * (it.x + it.y + it.z) / 3f;
                balanceJoint.slerpDrive = JointMath.AccelerationDrive(spring, damper, Mathf.Max(0f, maxTorque));
                appliedBalanceSpring = spring;
                appliedBalanceDamper = damper;
            }
        }

        void OnEnable()
        {
            if (balanceAnchor != null) balanceAnchor.gameObject.SetActive(true);
        }

        void OnDisable()
        {
            if (balanceAnchor != null) balanceAnchor.gameObject.SetActive(false);
        }

        void SetUpColliders(ActiveRagdollProfile prof)
        {
            ownColliders.Clear();
            foreach (var c in physicalRoot.GetComponentsInChildren<Collider>(true)) ownColliders.Add(c);
            var list = new List<Collider>(ownColliders);
            if (prof.ignoreSelfCollisions)
                for (int i = 0; i < list.Count; i++)
                    for (int j = i + 1; j < list.Count; j++)
                        Physics.IgnoreCollision(list[i], list[j], true);

            // The animated side (e.g. a CharacterController on the mover) must not collide with the body it drives.
            var targetSide = new HashSet<Collider>();
            if (target != null) targetSide.UnionWith(target.GetComponentsInChildren<Collider>(true));
            if (TargetMover != null) targetSide.UnionWith(TargetMover.GetComponentsInChildren<Collider>(true));
            foreach (var tc in targetSide)
                foreach (var oc in list)
                    if (tc != oc) Physics.IgnoreCollision(tc, oc, true);

            bodyMaterial = new PhysicsMat("Active Ragdoll Body") { dynamicFriction = prof.bodyFriction, staticFriction = prof.bodyFriction, bounciness = 0f, frictionCombine = PhysicsMatCombine.Average };
            footMaterial = new PhysicsMat("Active Ragdoll Foot") { dynamicFriction = prof.footFriction, staticFriction = prof.footFriction, bounciness = 0f, frictionCombine = PhysicsMatCombine.Maximum };
            slipMaterial = new PhysicsMat("Active Ragdoll Foot Slip") { dynamicFriction = prof.footSlipFriction, staticFriction = prof.footSlipFriction, bounciness = 0f, frictionCombine = PhysicsMatCombine.Minimum };
            feet.Clear();
            foreach (var b in bones)
            {
                if (b == null || b.body == null) continue;
                bool foot = b.group == BodyGroup.Foot;
                var cols = new List<Collider>();
                foreach (var c in b.body.GetComponentsInChildren<Collider>(true))
                {
                    if (c.attachedRigidbody != b.body) continue;
                    cols.Add(c);
                    if (c.sharedMaterial == null) c.sharedMaterial = foot ? footMaterial : bodyMaterial;
                }
                if (foot) feet.Add((b, cols.ToArray()));
            }
            footSlipping = new bool[feet.Count];
            footSupport = new float[feet.Count];
            footContacts = new FootContact[feet.Count];
            for (int i = 0; i < feet.Count; i++)
            {
                var fc = feet[i].bone.body.GetComponent<FootContact>();
                if (fc == null) fc = feet[i].bone.body.gameObject.AddComponent<FootContact>();
                fc.owner = this;
                footContacts[i] = fc;
            }
        }

        // Light parts (hands, feet, paws) have so little inertia that contact friction twists them more easily than
        // their acceleration-based muscles hold them, and they make the solver jitter. Give every body at least the
        // inertia of its mass at a fixed fraction of the character's size.
        void RaiseSmallInertias(ActiveRagdollProfile prof)
        {
            foreach (var b in bones)
                if (b != null && b.IsValid) b.physicalInertia = (b.body.inertiaTensor.x + b.body.inertiaTensor.y + b.body.inertiaTensor.z) / 3f;
            if (prof.minInertiaRadius <= 0f) return;
            var bounds = new Bounds();
            bool any = false;
            foreach (var c in ownColliders)
            {
                if (c == null) continue;
                if (!any) { bounds = c.bounds; any = true; }
                else bounds.Encapsulate(c.bounds);
            }
            if (!any) return;
            float r = prof.minInertiaRadius * bounds.size.y;
            foreach (var b in bones)
            {
                if (b == null || !b.IsValid) continue;
                float min = b.body.mass * r * r;
                Vector3 it = b.body.inertiaTensor;
                b.physicalInertia = (it.x + it.y + it.z) / 3f;
                if (it.x >= min && it.y >= min && it.z >= min) continue;
                b.body.inertiaTensor = new Vector3(Mathf.Max(it.x, min), Mathf.Max(it.y, min), Mathf.Max(it.z, min));
            }
        }

        // Inertia of the chain a joint moves (about the joint) relative to the body's own rotational inertia,
        // so one muscle frequency gives similar response at the hips and at the wrist.
        void ComputeLoads(ActiveRagdollProfile prof)
        {
            var children = new List<int>[bones.Count];
            for (int i = 0; i < bones.Count; i++) children[i] = new List<int>();
            for (int i = 0; i < bones.Count; i++)
                if (bones[i] != null && bones[i].parent >= 0) children[bones[i].parent].Add(i);

            float InertiaAbout(Rigidbody body, Vector3 point)
            {
                Vector3 it = body.inertiaTensor;
                return (it.x + it.y + it.z) / 3f + body.mass * (body.worldCenterOfMass - point).sqrMagnitude;
            }

            for (int i = 0; i < bones.Count; i++)
            {
                var b = bones[i];
                if (b == null || !b.IsValid) continue;
                b.load = 1f;
                if (b.joint == null || b.parent < 0) continue;
                Vector3 anchor = b.body.transform.TransformPoint(b.joint.anchor);
                Vector3 it = b.body.inertiaTensor;
                float own = Mathf.Max(1e-5f, (it.x + it.y + it.z) / 3f);
                float chain = 0f;
                var stack = new Stack<int>();
                stack.Push(i);
                while (stack.Count > 0)
                {
                    int k = stack.Pop();
                    chain += InertiaAbout(bones[k].body, anchor);
                    foreach (int c in children[k]) stack.Push(c);
                }
                // The caps are relative to the body's physical inertia, so raising a light part's inertia does not
                // also raise the strongest torque its joint may apply.
                float physical = Mathf.Clamp(b.physicalInertia / own, 1e-3f, 1f);
                b.load = Mathf.Clamp(chain / own, 1f, Mathf.Max(1f, prof.maxInertiaCompensation * physical));

                // Stance support: with the foot planted, a leg joint carries the whole body, so it is driven as if
                // it moved the inertia of every body about the joint.
                float whole = 0f;
                foreach (var o in bones) if (o != null && o.IsValid) whole += InertiaAbout(o.body, anchor);
                b.supportLoad = Mathf.Clamp(whole / own, b.load, Mathf.Max(b.load, prof.maxSupportCompensation * physical));
            }

            // Core balance: the hips' balance drive acts with the whole body's inertia about the hips.
            foreach (var b in bones) if (b != null) b.balanceLoad = 1f;
            var hipsBone = RootBone;
            if (hipsBone != null && hipsBone.IsValid)
            {
                Vector3 it = hipsBone.body.inertiaTensor;
                float own = Mathf.Max(1e-5f, (it.x + it.y + it.z) / 3f);
                float whole = 0f;
                foreach (var o in bones) if (o != null && o.IsValid) whole += InertiaAbout(o.body, hipsBone.body.worldCenterOfMass);
                hipsBone.balanceLoad = Mathf.Clamp(whole / own, 1f, prof.maxBalanceCompensation);
            }

            foreach (var b in bones) if (b != null) b.supportFoot = -1;
            for (int f = 0; f < feet.Count; f++)
                for (var b = feet[f].bone; b != null && (b.group == BodyGroup.Foot || b.group == BodyGroup.Leg); b = b.parent >= 0 ? bones[b.parent] : null)
                    b.supportFoot = f;
        }

        void BuildNeighbours()
        {
            neighbours = new List<int>[bones.Count];
            for (int i = 0; i < bones.Count; i++) neighbours[i] = new List<int>();
            for (int i = 0; i < bones.Count; i++)
            {
                if (bones[i] == null || bones[i].parent < 0) continue;
                neighbours[i].Add(bones[i].parent);
                neighbours[bones[i].parent].Add(i);
            }
            unpinVisited = new bool[bones.Count];

            // Bones ordered so that every child comes before its parent (for subtree sums).
            var order = new List<int>(bones.Count);
            var seen = new bool[bones.Count];
            void Visit(int i)
            {
                if (seen[i]) return;
                seen[i] = true;
                foreach (int n in neighbours[i])
                    if (bones[n] != null && bones[n].parent == i) Visit(n);
                order.Add(i);
            }
            for (int i = 0; i < bones.Count; i++)
                if (bones[i] != null && bones[i].IsValid && bones[i].parent < 0) Visit(i);
            childrenFirst = order.ToArray();
            subtreeMass = new float[bones.Count];
            subtreeMoment = new Vector3[bones.Count];
        }

        // Joint-space gravity compensation: every joint gets the torque that holds the parts below it against gravity,
        // applied as an equal and opposite pair on its two bodies, so it adds no net force or torque to the character.
        void CompensateGravity(ActiveRagdollProfile prof)
        {
            if (prof.muscleGravityCompensation <= 0f) return;
            Vector3 g = Physics.gravity;
            foreach (int i in childrenFirst)
            {
                var b = bones[i];
                subtreeMass[i] = b.body.mass;
                subtreeMoment[i] = b.body.mass * b.body.worldCenterOfMass;
            }
            foreach (int i in childrenFirst)
            {
                int p = bones[i].parent;
                if (p < 0) continue;
                subtreeMass[p] += subtreeMass[i];
                subtreeMoment[p] += subtreeMoment[i];
            }
            // Only while standing: getting up is left to the pins, so the lift stays gradual.
            if (state != RagdollState.Following && state != RagdollState.Staggering) return;
            float global = muscleWeight * stateMuscle * prof.muscleGravityCompensation;
            if (global <= 0f) return;
            foreach (int i in childrenFirst)
            {
                var b = bones[i];
                if (b.parent < 0 || b.joint == null || subtreeMass[i] <= 0f) continue;
                float w = Mathf.Clamp01(b.muscle * b.muscleState * prof.MuscleMultiplier(b)) * global;
                if (w <= 0f) continue;
                Vector3 anchor = b.body.transform.TransformPoint(b.joint.anchor);
                Vector3 com = subtreeMoment[i] / subtreeMass[i];
                Vector3 hold = -Vector3.Cross(com - anchor, subtreeMass[i] * g) * w;
                if (hold.sqrMagnitude < 1e-8f) continue;
                b.body.AddTorque(hold);
                bones[b.parent].body.AddTorque(-hold);
            }
        }

        void BuildMapping()
        {
            mapping.Clear();
            var shownRoot = visualRoot != null ? visualRoot : physicalRoot;
            visualRenderers = shownRoot != null ? shownRoot.GetComponentsInChildren<Renderer>(true) : Array.Empty<Renderer>();
            if (target == null) return;
            var targetLookup = new NameLookup(target);
            if (visualRoot != null)
            {
                var boneOfVisual = new Dictionary<Transform, int>();
                for (int i = 0; i < bones.Count; i++)
                    if (bones[i] != null && bones[i].IsValid && bones[i].visual != null) boneOfVisual[bones[i].visual] = i;
                // GetComponentsInChildren is depth-first, so parents come before their children.
                foreach (var t in visualRoot.GetComponentsInChildren<Transform>(true))
                {
                    if (t == visualRoot) continue;
                    if (boneOfVisual.TryGetValue(t, out int bi)) mapping.Add(new MapEntry { visual = t, target = bones[bi].target, bone = bi });
                    else
                    {
                        var tt = targetLookup.Find(t.name);
                        if (tt != null) mapping.Add(new MapEntry { visual = t, target = tt, bone = -1 });
                    }
                }
            }
            else if (physicalRoot != null)
            {
                // Bodies are the visible bones: animate the bones that have no body in or below them (fingers, toes...).
                foreach (var t in physicalRoot.GetComponentsInChildren<Transform>(true))
                {
                    if (t == physicalRoot || t.GetComponentInChildren<Rigidbody>(true) != null) continue;
                    var tt = targetLookup.Find(t.name);
                    if (tt != null) mapping.Add(new MapEntry { visual = t, target = tt, bone = -1 });
                }
            }
        }

        void OnDestroy()
        {
            if (runtimeProfile != null) Destroy(runtimeProfile);
            if (bodyMaterial != null) Destroy(bodyMaterial);
            if (footMaterial != null) Destroy(footMaterial);
            if (slipMaterial != null) Destroy(slipMaterial);
            if (balanceAnchor != null) Destroy(balanceAnchor.gameObject);
        }

        void FixedUpdate()
        {
            if (!initialized) return;
            var root = RootBone;
            if (root == null || !root.IsValid) return;

            float dt = Time.fixedDeltaTime;
            var prof = Profile;
            recentImpulse *= Mathf.Exp(-dt / HitWindow);
            recentLegImpulse *= Mathf.Exp(-dt / HitWindow);
            ReadTargets(prof, dt);

            PoseDistance = Vector3.Distance(root.body.position, root.targetPosition);
            PoseHorizontalDistance = Vector3.ProjectOnPlane(root.body.position - root.targetPosition, Vector3.up).magnitude;
            PoseAngle = Quaternion.Angle(root.body.rotation, root.targetRotation);

            UpdateState(prof, dt);
            UpdateFeet(prof);
            UpdateSupport(prof, dt);
            DriveMuscles(prof);
            CompensateGravity(prof);
            DrivePins(prof, dt);
            DriveBalance(prof);
        }

        // Without stepping logic a planted foot far from its animated position would lock the stance (the body
        // leans like a plank). Such feet slide on low friction while their pin pulls them back under the body.
        void UpdateFeet(ActiveRagdollProfile prof)
        {
            float dt = Time.fixedDeltaTime;
            bool standing = state != RagdollState.Fallen;
            for (int i = 0; i < feet.Count; i++)
            {
                bool support = standing && footContacts[i] != null && footContacts[i].Grounded;
                footSupport[i] = Mathf.MoveTowards(footSupport[i], support ? 1f : 0f, dt * 10f);
            }
            // Only for a standing stance: while moving, feet need their grip to push and brake.
            var root = RootBone;
            float targetSpeed = root != null ? Vector3.ProjectOnPlane(root.targetVelocity, Vector3.up).magnitude : 0f;
            bool active = prof.footSlip && state != RagdollState.Fallen && HoldsPosition && (state == RagdollState.GettingUp || targetSpeed < prof.footSlipMaxSpeed);
            for (int i = 0; i < feet.Count; i++)
            {
                var (b, cols) = feet[i];
                Vector3 err = Vector3.ProjectOnPlane(b.targetPosition - b.body.position, Vector3.up);
                bool slip = footSlipping[i];
                if (!active) slip = false;
                else if (state == RagdollState.GettingUp || err.magnitude > prof.footSlipDistance) slip = true;
                else if (err.magnitude < prof.footSlipDistance * 0.4f) slip = false;
                if (slip == footSlipping[i]) continue;
                footSlipping[i] = slip;
                foreach (var c in cols)
                    if (c.sharedMaterial == footMaterial || c.sharedMaterial == slipMaterial) c.sharedMaterial = slip ? slipMaterial : footMaterial;
            }
        }

        // A leg supports the body when its foot stands on something near where the animation plants it. With an
        // animated foot planted but no supporting leg for a moment (feet swept or kicked away), the hips pin stops
        // carrying the whole body and gravity takes over.
        void UpdateSupport(ActiveRagdollProfile prof, float dt)
        {
            bool standing = state == RagdollState.Following || state == RagdollState.Staggering;
            bool planted = false, supported = false;
            float ground = TargetMover != null ? TargetMover.position.y : 0f;
            // While the animated character is in the air (a jump, a drop) its feet stay near its root, but nothing is
            // expected under them.
            var root = RootBone;
            var moverController = MoverController();
            bool airborne = moverController != null && moverController.enabled ? !moverController.isGrounded
                : root != null && Mathf.Abs(root.targetVelocity.y) > 0.6f;
            if (airborne) standing = false;
            for (int i = 0; i < feet.Count && standing; i++)
            {
                var b = feet[i].bone;
                // An animated foot in the air (swing, jump) needs no support, except while staggering: a hit reaction
                // may lift both feet, but the body still has to stand on something.
                if (b.targetPosition.y - ground > 0.18f && state != RagdollState.Staggering) continue;
                planted = true;
                if (footContacts[i] != null && footContacts[i].Grounded &&
                    Vector3.ProjectOnPlane(b.body.position - b.targetPosition, Vector3.up).magnitude <= prof.supportDistance)
                    supported = true;
            }
            unsupportedTime = standing && planted && !supported ? unsupportedTime + dt : 0f;
            float goal = unsupportedTime > prof.supportLossTime ? 0f : 1f;
            supportFactor = Mathf.MoveTowards(supportFactor, goal, dt / 0.1f);
            if (unsupportedTime > prof.maxUnsupportedTime) Fall();
        }

        static Vector3 Capture(Vector3 com, Vector3 vel, float ground, float g)
        {
            float h = Mathf.Max(0.3f, com.y - ground);
            Vector3 c = com + vel * Mathf.Sqrt(h / g);
            c.y = 0f;
            return c;
        }

        bool IsSlipping(RagdollBone b)
        {
            for (int i = 0; i < feet.Count; i++)
                if (feet[i].bone == b) return footSlipping[i];
            return false;
        }

        void ReadTargets(ActiveRagdollProfile prof, float dt)
        {
            float teleport2 = prof.teleportDistance * prof.teleportDistance;
            bool fresh = !hasPreviousTargets;
            foreach (var b in bones)
            {
                if (b == null || !b.IsValid) continue;
                var t = b.target;
                Quaternion q = t.rotation * b.targetToBodyRotation;
                Vector3 pos = t.position + t.rotation * b.targetToBodyPosition;
                if (fresh || (pos - b.previousTargetPosition).sqrMagnitude > teleport2)
                {
                    b.targetVelocity = Vector3.zero;
                    b.targetAngularVelocity = Vector3.zero;
                }
                else
                {
                    b.targetVelocity = (pos - b.previousTargetPosition) / dt;
                    b.targetAngularVelocity = JointMath.RotationError(b.previousTargetRotation, q) / dt;
                }
                b.previousTargetPosition = b.targetPosition = pos;
                b.previousTargetRotation = b.targetRotation = q;
            }
            hasPreviousTargets = true;
        }

        void DriveMuscles(ActiveRagdollProfile prof)
        {
            float global = muscleWeight * stateMuscle;
            foreach (var b in bones)
            {
                if (b == null || b.joint == null || b.parent < 0 || !b.IsValid) continue;
                var parent = bones[b.parent];
                float w = Mathf.Max(0f, global * b.muscle * b.muscleState * prof.MuscleMultiplier(b));

                // Joint writes wake the bodies, so only write what changed (lets idle and limp ragdolls sleep).
                if (w > 0f)
                {
                    Quaternion desiredLocal = Quaternion.Inverse(parent.targetRotation) * b.targetRotation;
                    Quaternion target = JointMath.TargetRotation(b.jointFrame, desiredLocal, b.jointStartLocal);
                    Vector3 spin = Vector3.zero;
                    if (prof.velocityFeedForward)
                    {
                        Vector3 relative = b.targetAngularVelocity - parent.targetAngularVelocity;
                        spin = JointMath.TargetAngularVelocity(b.jointFrame, Quaternion.Inverse(b.targetRotation) * relative);
                    }
                    if (!b.hasAppliedTarget || Mathf.Abs(Quaternion.Dot(target, b.appliedTargetRotation)) < 0.9999995f)
                    {
                        b.joint.targetRotation = target;
                        b.appliedTargetRotation = target;
                    }
                    if (!b.hasAppliedTarget || (spin - b.appliedTargetAngularVelocity).sqrMagnitude > 1e-6f)
                    {
                        b.joint.targetAngularVelocity = spin;
                        b.appliedTargetAngularVelocity = spin;
                    }
                    b.hasAppliedTarget = true;
                }
                var grp = prof.Group(b.group);
                float omega = 2f * Mathf.PI * prof.muscleFrequency * grp.stiffness;
                float kp = omega * omega;
                float kd = 2f * prof.muscleDampingRatio * grp.damping * omega;
                float load = prof.inertiaCompensation ? b.load : 1f;
                if (prof.stanceSupport && b.supportFoot >= 0 && b.supportFoot < footSupport.Length)
                    load = Mathf.Lerp(load, b.supportLoad, footSupport[b.supportFoot]);
                float spring = kp * w * load;
                float damper = kd * Mathf.Sqrt(w) * load; // keeps the damping ratio when the muscle weakens
                if (Mathf.Abs(spring - b.appliedSpring) > 1e-3f * (1f + spring) || Mathf.Abs(damper - b.appliedDamper) > 1e-3f * (1f + damper))
                {
                    b.joint.slerpDrive = JointMath.AccelerationDrive(spring, damper);
                    b.appliedSpring = spring;
                    b.appliedDamper = damper;
                }
            }
        }

        void DrivePins(ActiveRagdollProfile prof, float dt)
        {
            float global = pinWeight * statePin;
            if (global <= 0f || prof.pinFrequency <= 0f) return;
            float omega = 2f * Mathf.PI * prof.pinFrequency;
            float zeta = prof.pinDampingRatio;
            float g = Physics.gravity.y > -0.01f ? 9.81f : -Physics.gravity.y;
            float capG = state == RagdollState.GettingUp ? Mathf.Min(prof.maxPinAcceleration, prof.getUpMaxAcceleration) : prof.maxPinAcceleration;
            float maxLinear = capG * g * pinCapScale;
            float maxAngular = prof.maxPinAngularAcceleration * pinCapScale;
            var root = RootBone;
            foreach (var b in bones)
            {
                if (b == null || !b.IsValid) continue;
                float w = global * b.pin * b.pinState * prof.PinMultiplier(b);
                if (w <= 0f) continue;
                var grp = prof.Group(b.group);
                var body = b.body;
                float wp = w * Mathf.Lerp(grp.pinPosition, 1f, b.group == BodyGroup.Foot && IsSlipping(b) ? 1f : pinAssist);
                if (wp > 0f && maxLinear > 0f)
                {
                    Vector3 v = body.GetVelocity();
                    Vector3 goal = b.targetPosition, goalVelocity = b.targetVelocity;
                    if (state == RagdollState.GettingUp)
                    {
                        // Lead the body from where it lay to the pose as the get-up blends in, so it rises at the
                        // pace of the blend rather than as fast as the pins can pull.
                        goal = Vector3.Lerp(b.getUpFrom, b.targetPosition, statePin);
                        goalVelocity *= statePin;
                    }
                    Vector3 a = JointMath.StablePD(goal - body.position, v, goalVelocity - v, omega, zeta, dt);
                    Vector3 f = Vector3.ClampMagnitude(a, maxLinear) * wp;
                    if (b == root)
                    {
                        f -= Physics.gravity * (prof.hipsGravityCompensation * wp * supportFactor);
                        // Acts on the whole body, as a hips constraint to the animation would (except while getting
                        // up, when every body is pinned on its own). Part of it is spread over all bodies by mass, so
                        // following the animation does not whip the trunk about the hips.
                        if (prof.hipsPinCarriesBody && body.mass > 0f)
                        {
                            float carry = (1f - pinAssist) * supportFactor;
                            float spread = prof.hipsPinSpread * carry;
                            if (spread > 0f)
                                foreach (var o in bones)
                                    if (o != null && o.IsValid && o != b) o.body.AddForce(f * spread, ForceMode.Acceleration);
                            f *= spread + (1f - spread) * Mathf.Lerp(1f, totalMass / body.mass, carry);
                        }
                    }
                    if (f.sqrMagnitude > 1e-6f) body.AddForce(f, ForceMode.Acceleration);
                }
                float wr = w * Mathf.Lerp(grp.pinRotation, 1f, pinAssist);
                if (wr > 0f && maxAngular > 0f)
                {
                    Vector3 av = body.angularVelocity;
                    Vector3 alpha = JointMath.StablePD(JointMath.RotationError(body.rotation, b.targetRotation), av, b.targetAngularVelocity - av, omega, zeta, dt);
                    Vector3 tq = Vector3.ClampMagnitude(alpha, maxAngular) * wr;
                    if (tq.sqrMagnitude > 1e-6f) body.AddTorque(tq, ForceMode.Acceleration);
                }
            }
        }

        void UpdateState(ActiveRagdollProfile prof, float dt)
        {
            stateTime += dt;
            if (state == RagdollState.Following || state == RagdollState.Staggering)
            {
                float regain = prof.regainRate * dt;
                foreach (var b in bones)
                {
                    if (b == null) continue;
                    b.pinState = Mathf.MoveTowards(b.pinState, 1f, regain);
                    b.muscleState = Mathf.MoveTowards(b.muscleState, 1f, regain);
                }
            }

            switch (state)
            {
                case RagdollState.Following:
                    BlendWeights(prof, 1f, 1f, dt);
                    // Where the hips sit over the root in the standing animation, for realigning after get-up clips.
                    if (stateTime > 1f && TargetMover != null && Vector3.ProjectOnPlane(RootBone.targetVelocity, Vector3.up).sqrMagnitude < 0.01f)
                        standingHipsLocal = Vector3.Lerp(standingHipsLocal,
                            Quaternion.Inverse(TargetMover.rotation) * (RootBone.target.position - TargetMover.position), dt * 2f);
                    pinCapScale = 1f;
                    pinAssist = Mathf.MoveTowards(pinAssist, 0f, dt / prof.getUpAssistFade);
                    if (LostBalance(prof)) Fall();
                    break;
                case RagdollState.Staggering:
                    BlendWeights(prof, prof.staggerMuscleWeight, prof.staggerPinWeight, dt);
                    FollowBody(prof, dt);
                    // Pick the clip once the hit has moved the body, so its direction is known.
                    if (staggerClipPending && stateTime >= 0.04f) { staggerClipPending = false; PlayStaggerClip(prof); }
                    if (staggerClipHash != 0 && staggerClipLength <= 0f)
                    {
                        var next = targetAnimator.GetNextAnimatorStateInfo(0);
                        var current = targetAnimator.GetCurrentAnimatorStateInfo(0);
                        if (next.shortNameHash == staggerClipHash) staggerClipLength = next.length;
                        else if (current.shortNameHash == staggerClipHash) staggerClipLength = current.length;
                    }
                    // A reaction clip runs to its end before the stagger can finish.
                    float staggerTime = Mathf.Max(prof.staggerDuration, staggerClipLength * 0.85f);
                    pinCapScale = 1f;
                    pinAssist = 0f;
                    if (LostBalance(prof)) Fall();
                    else if (stateTime >= staggerTime && supportFactor >= 0.95f && (!HoldsPosition || PoseDistance <= prof.recoverDistance)) SetState(RagdollState.Following);
                    else if (stateTime >= staggerTime + prof.staggerDuration * 2f) Fall();
                    break;
                case RagdollState.Fallen:
                    BlendWeights(prof, prof.fallenMuscleWeight, 0f, dt);
                    pinAssist = 0f;
                    var root = RootBone;
                    float speed = root != null ? root.body.GetVelocity().magnitude : 0f;
                    settleTimer = speed < prof.settledSpeed ? settleTimer + dt : 0f;
                    // Getting up needs pins that hold the hips' position.
                    bool mayGetUp = prof.autoGetUp && HoldsPosition && stateTime >= prof.minFallenTime;
                    bool settled = settleTimer >= prof.settleTime || stateTime >= prof.maxFallenTime;
                    if (mayGetUp && settled) GetUp();
                    break;
                case RagdollState.GettingUp:
                    bool withClip = getUpClipLength > 0f;
                    if (withClip) RealignAfterGetUpClip(dt);
                    float muscleTime = withClip ? prof.getUpClipBlend : prof.getUpMuscleTime;
                    stateMuscle = Mathf.Lerp(getUpFromMuscle, 1f, Mathf.Clamp01(stateTime / Mathf.Max(0.01f, muscleTime)));
                    float delay = withClip ? 0f : prof.getUpMuscleTime * 0.5f;
                    float duration = withClip ? prof.getUpClipBlend : prof.getUpDuration;
                    float t = Mathf.Clamp01((stateTime - delay) / duration);
                    float k = prof.getUpCurve != null && prof.getUpCurve.length > 0 ? Mathf.Clamp01(prof.getUpCurve.Evaluate(t)) : t;
                    statePin = k;
                    pinCapScale = k;
                    pinAssist = prof.getUpAssist;
                    bool reached = (!HoldsPosition || PoseDistance <= prof.recoverDistance) && PoseAngle <= prof.fallAngle * 0.5f;
                    float end = withClip ? getUpClipLength : delay + duration;
                    if (t >= 1f && stateTime >= end && (reached || stateTime >= end + prof.getUpTimeout))
                    {
                        failedGetUps = reached ? 0 : failedGetUps + 1;
                        SetState(RagdollState.Following);
                    }
                    break;
            }
        }

        bool LostBalance(ActiveRagdollProfile prof)
        {
            // Height differences (jumping, stepping off a ledge) are not a loss of balance unless they get very large.
            bool lost = (HoldsPosition && (PoseHorizontalDistance > prof.knockOutDistance || PoseDistance > prof.knockOutDistance * 2f)) ||
                        (HoldsRotation && PoseAngle > prof.fallAngle);
            lostTimer = lost ? lostTimer + Time.fixedDeltaTime : 0f;
            return lostTimer > prof.knockOutTime || (HoldsPosition && PoseHorizontalDistance > prof.knockOutDistance * 2f);
        }

        /// <summary>True for colliders that belong to this ragdoll's bodies.</summary>
        public bool IsOwnCollider(Collider c) => c != null && ownColliders.Contains(c);

        void BlendWeights(ActiveRagdollProfile prof, float muscleTarget, float pinTarget, float dt)
        {
            float step = dt / Mathf.Max(0.01f, prof.weightBlendTime);
            stateMuscle = Mathf.MoveTowards(stateMuscle, muscleTarget, step);
            statePin = Mathf.MoveTowards(statePin, pinTarget, step);
        }

        void SetState(RagdollState next)
        {
            var prev = state;
            state = next;
            stateTime = 0f;
            if (prev == next) return;
            StateChanged?.Invoke(prev, next);
            onStateChanged?.Invoke(next);
        }

        internal void HandleCollision(RagdollBone bone, Collision collision)
        {
            if (!initialized || collision.collider == null || bone == null) return;
            if (ownColliders.Contains(collision.collider)) return;
            var prof = Profile;
            if ((prof.impactLayers.value & (1 << collision.gameObject.layer)) == 0) return;
            if (TargetMover != null && collision.collider.transform.IsChildOf(TargetMover)) return;
            if (prof.ignoreSupportContacts && IsSupportContact(collision)) return;
            float impulse = collision.impulse.magnitude;
            if (impulse <= 0f) return;
            LastHitCollider = collision.collider;
            Impact?.Invoke(bone, impulse);
            ReactToHit(bone, impulse);
        }

        // Ground under the character (static or kinematic, normal mostly vertical) is support, not a hit.
        static bool IsSupportContact(Collision collision)
        {
            var other = collision.rigidbody;
            if (other != null && !other.isKinematic) return false;
            for (int i = 0; i < collision.contactCount; i++)
                if (Mathf.Abs(Vector3.Dot(collision.GetContact(i).normal, Vector3.up)) > 0.6f) return true;
            return false;
        }

        void ReactToHit(RagdollBone bone, float impulse)
        {
            if (!initialized || state == RagdollState.Fallen) return;
            var prof = Profile;
            float partSpeed = impulse / Mathf.Max(0.01f, bone.body.mass);
            float unpin = Mathf.Clamp01((partSpeed - prof.hitDeadZone) / prof.hitResistance);
            if (unpin > 0f)
            {
                Unpin(bone.index, unpin, prof);
                // Legs carry the body: a blow to them also takes away the hips' hold.
                var root = RootBone;
                if (root != null && (bone.group == BodyGroup.Leg || bone.group == BodyGroup.Foot))
                    root.pinState = Mathf.Max(0f, root.pinState - unpin * prof.legHitUnpinsHips);
            }
            // One blow usually lands on several parts over a step or two (a ball on the arm, then the chest), so the
            // whole-body reaction looks at the impulse received in the last few hundredths of a second.
            recentImpulse += impulse;
            if (bone.group == BodyGroup.Leg || bone.group == BodyGroup.Foot) recentLegImpulse += impulse;
            float bodySpeed = recentImpulse / Mathf.Max(0.01f, totalMass);
            // Only a standing body trips; a body getting up brushes its legs against the ground and steps by design.
            bool tripped = CanMove && prof.tripSpeed > 0f && recentLegImpulse / Mathf.Max(0.01f, totalMass) >= prof.tripSpeed;
            if (bodySpeed >= prof.knockDownSpeed || tripped) Fall();
            else if (bodySpeed >= prof.staggerSpeed && state != RagdollState.GettingUp) Stagger();
        }

        void Unpin(int start, float amount, ActiveRagdollProfile prof)
        {
            if (start < 0 || start >= bones.Count) return;
            Array.Clear(unpinVisited, 0, unpinVisited.Length);
            unpinQueue.Clear();
            unpinQueue.Enqueue((start, 0));
            unpinVisited[start] = true;
            while (unpinQueue.Count > 0)
            {
                var (i, hops) = unpinQueue.Dequeue();
                float a = amount * Mathf.Pow(prof.unpinFalloff, hops);
                if (a < 0.01f) continue;
                var b = bones[i];
                b.pinState = Mathf.Max(0f, b.pinState - a);
                b.muscleState = Mathf.Max(0f, b.muscleState - a * prof.hitMuscleLoss);
                foreach (int n in neighbours[i])
                    if (!unpinVisited[n]) { unpinVisited[n] = true; unpinQueue.Enqueue((n, hops + 1)); }
            }
        }

        // A get-up clip may end with the hips away from the character's root; when it hands back to the standing
        // animation the hips would jump there. Over that blend the root is moved under the hips instead.
        void RealignAfterGetUpClip(float dt)
        {
            var root = RootBone;
            var mover = TargetMover;
            if (root == null || mover == null || targetAnimator == null) return;
            bool leaving = targetAnimator.IsInTransition(0) && targetAnimator.GetCurrentAnimatorStateInfo(0).shortNameHash == getUpClipHash;
            if (!leaving) return;
            if (!getUpRealigned)
            {
                getUpRealigned = true;
                getUpRealign = Vector3.ProjectOnPlane(root.target.position - mover.position - mover.rotation * standingHipsLocal, Vector3.up);
            }
            float blend = Mathf.Max(0.05f, targetAnimator.GetAnimatorTransitionInfo(0).duration);
            Vector3 step = getUpRealign * Mathf.Min(1f, dt / blend);
            var cc = MoverController();
            if (cc != null && cc.enabled) cc.Move(cc.isGrounded ? step + Vector3.down * 0.02f : step);
            else mover.position += step;
        }

        CharacterController MoverController()
        {
            if (cachedMoverControllerOf != TargetMover)
            {
                cachedMoverControllerOf = TargetMover;
                cachedMoverController = TargetMover != null ? TargetMover.GetComponent<CharacterController>() : null;
            }
            return cachedMoverController;
        }

        bool LiesFaceUp()
        {
            var root = RootBone;
            return root != null && Vector3.Dot(root.body.rotation * rootForwardLocal, Vector3.up) > 0f;
        }

        // Puts the animated character where the fallen body lies, facing the way it can stand up.
        void SnapTargetToBody()
        {
            var root = RootBone;
            var mover = TargetMover;
            if (root == null || mover == null) return;

            Vector3 hips = root.body.position;
            bool faceUp = LiesFaceUp();
            Vector3 headPos = TryGetBone(HumanBodyBones.Head, out var head) ? head.body.position : hips + root.body.rotation * Vector3.up;
            Vector3 toHead = Vector3.ProjectOnPlane(headPos - hips, Vector3.up);
            // Face up: sit up and stand facing the feet. Face down: push up and stand facing the head.
            Vector3 look = faceUp ? -toHead : toHead;
            if (look.sqrMagnitude < 1e-4f) look = Vector3.ProjectOnPlane(mover.forward, Vector3.up);
            if (look.sqrMagnitude < 1e-4f) look = Vector3.forward;

            Quaternion newRot = Quaternion.LookRotation(look.normalized, Vector3.up);
            Vector3 offset = newRot * (Quaternion.Inverse(mover.rotation) * (root.target.position - mover.position));
            Vector3 newPos = new Vector3(hips.x - offset.x, mover.position.y, hips.z - offset.z);
            float heightAboveGround = 0f;
            if (TryGroundBelow(mover.position + Vector3.up * 0.5f, out float oldGround)) heightAboveGround = Mathf.Max(0f, mover.position.y - oldGround);
            if (TryGroundBelow(new Vector3(newPos.x, hips.y + 0.5f, newPos.z), out float newGround)) newPos.y = newGround + heightAboveGround;

            var cc = MoverController();
            bool ccEnabled = cc != null && cc.enabled;
            if (ccEnabled) cc.enabled = false;
            mover.SetPositionAndRotation(newPos, newRot);
            if (ccEnabled) cc.enabled = true;
            hasPreviousTargets = false;
        }

        bool TryGroundBelow(Vector3 from, out float groundY)
        {
            groundY = 0f;
            var hits = Physics.RaycastAll(from, Vector3.down, 10f, Profile.groundLayers, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            bool found = false;
            foreach (var h in hits)
            {
                if (ownColliders.Contains(h.collider)) continue;
                if (TargetMover != null && h.collider.transform.IsChildOf(TargetMover)) continue;
                if (target != null && h.collider.transform.IsChildOf(target)) continue;
                if (h.distance < best) { best = h.distance; groundY = h.point.y; found = true; }
            }
            return found;
        }

        bool AnyVisualVisible()
        {
            foreach (var r in visualRenderers)
                if (r != null && r.isVisible) return true;
            return visualRenderers.Length == 0;
        }

        void LateUpdate()
        {
            if (!initialized || mapping.Count == 0) return;
            float w = mappingWeight;
            // Off screen, keep only the root up to date so the renderers' bounds follow the body.
            bool rootOnly = Profile.cullInvisibleMapping && !AnyVisualVisible();
            foreach (var e in mapping)
            {
                if (e.visual == null || e.target == null) continue;
                if (rootOnly && e.bone != rootIndex) continue;
                if (e.bone < 0)
                {
                    // Writing a transform is the expensive part; skip bones whose animated rotation did not change.
                    var local = e.target.localRotation;
                    if (e.visual.localRotation != local) e.visual.localRotation = local;
                    continue;
                }
                var b = bones[e.bone];
                var bt = b.body.transform; // interpolated pose
                Quaternion rot = bt.rotation * b.bodyToVisualRotation;
                e.visual.rotation = w >= 1f ? rot : Quaternion.Slerp(e.target.rotation, rot, w);
                if (e.bone == rootIndex)
                {
                    Vector3 pos = bt.position + bt.rotation * b.bodyToVisualPosition;
                    e.visual.position = w >= 1f ? pos : Vector3.Lerp(e.target.position, pos, w);
                }
            }
        }

        void OnDrawGizmosSelected()
        {
            if (!Application.isPlaying || !initialized) return;
            foreach (var b in bones)
            {
                if (b == null || !b.IsValid) continue;
                Gizmos.color = Color.Lerp(Color.red, Color.green, b.pinState);
                Gizmos.DrawLine(b.body.position, b.targetPosition);
                Gizmos.DrawWireSphere(b.targetPosition, 0.02f);
            }
            Gizmos.color = Color.yellow;
            Gizmos.DrawWireSphere(CenterOfMass, 0.05f);
        }
    }
}
