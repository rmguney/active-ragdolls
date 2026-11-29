using System;
using System.Collections.Generic;
using UnityEngine;

namespace ActiveRagdolls
{
    /// <summary>Options for <see cref="RagdollBuilder.Build"/>.</summary>
    [Serializable]
    public class RagdollBuildSettings
    {
        [Tooltip("Total mass of all body parts (kg).")]
        [Min(0.01f)] public float totalMass = 70f;
        [Tooltip("Bodies in the trunk: 1 = the hips carry the head and arms (round or stiff-bodied characters), " +
                 "2 = hips and chest, 3 = hips, spine and chest (a bendable torso).")]
        [Range(1, 3)] public int torsoBodies = 3;
        [Tooltip("Add hand bodies (otherwise the forearm collider covers the hand).")]
        public bool includeHands = true;
        [Tooltip("Limit joint angles to anatomical ranges.")]
        public bool jointLimits = true;
        [Tooltip("Knees and elbows bend one way, like a human's. Turn off for cartoon or animal rigs whose animation bends them both ways.")]
        public bool oneWayHinges = true;
        [Tooltip("Fit colliders and masses to the skinned mesh. Needs readable mesh data (always available in the editor; " +
                 "at runtime enable Read/Write on the model). Without it, human proportions are assumed.")]
        public bool fitToMesh = true;
        [Tooltip("Masses from the fitted collider volumes instead of human proportions (Winter's table). For cartoon or " +
                 "animal bodies whose proportions are far from human; a human's chest volume holds far less mass than its share.")]
        public bool massFromVolume = false;
        [Tooltip("Largest mass ratio between two connected bodies. Joint chains become unstable beyond about 10.")]
        [Min(1f)] public float maxMassRatio = 8f;
        [Tooltip("Scales collider thickness.")]
        [Min(0.1f)] public float thickness = 1f;
        [Tooltip("Profile assigned to the new ActiveRagdoll (optional).")]
        public ActiveRagdollProfile profile;
    }

    /// <summary>
    /// Turns a humanoid character into an active ragdoll. The original object stays the animated target,
    /// a stripped copy becomes the visible skeleton, and a separate flat set of rigidbodies with
    /// ConfigurableJoints (anatomical joint frames and limits) is the simulated body. Colliders and masses are
    /// fitted to the skinned mesh when it can be read (like a physics asset generator), otherwise taken from
    /// human proportions. An <see cref="ActiveRagdoll"/> on a new parent object ties them together.
    /// Works in the editor and at runtime.
    /// </summary>
    public static class RagdollBuilder
    {
        enum Shape { Box, Capsule, Sphere }

        enum Joint { None, Spine, Neck, Shoulder, Elbow, Wrist, Hip, Knee, Ankle }

        class PartDef
        {
            public HumanBodyBones bone;
            public HumanBodyBones parent = HumanBodyBones.LastBone;
            public HumanBodyBones toward = HumanBodyBones.LastBone; // child bone the limb points at
            public Shape shape;
            public Joint joint;
            public float mass;    // fraction of total mass (human proportions)
            public float radius;  // capsule radius as a fraction of character height (human proportions)
            public bool optional; // end of a limb: left out when no skin is weighted to it
            public bool wholeTrunk; // the hips body is the whole trunk
            public Transform transform;
            public List<Vector3> points;
        }

        // Anatomical ranges in degrees: flexion, extension (about the flexion axis), twist (about the limb),
        // and the swing cone limit about the third axis.
        static readonly Dictionary<Joint, Vector4> Limits = new Dictionary<Joint, Vector4>
        {
            { Joint.Spine, new Vector4(35, 25, 30, 25) },
            { Joint.Neck, new Vector4(45, 40, 50, 35) },
            { Joint.Shoulder, new Vector4(110, 50, 70, 80) },
            // Hinges (elbow, knee) keep a one-way flexion range but some off-axis play: animation rigs rarely bend
            // exactly about the axis derived from the bind pose.
            { Joint.Elbow, new Vector4(145, 2, 80, 20) },
            { Joint.Wrist, new Vector4(70, 70, 20, 35) },
            { Joint.Hip, new Vector4(110, 25, 40, 40) },
            { Joint.Knee, new Vector4(140, 2, 25, 15) },
            { Joint.Ankle, new Vector4(35, 50, 25, 30) },
        };

        static readonly HumanBodyBones[] ChestCandidates = { HumanBodyBones.Chest, HumanBodyBones.UpperChest, HumanBodyBones.Spine };

        const int MinFitPoints = 12;

        /// <summary>Builds an active ragdoll from a humanoid Animator. Returns the new ActiveRagdoll.</summary>
        public static ActiveRagdoll Build(Animator source, RagdollBuildSettings settings = null)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (!source.isHuman || source.avatar == null || !source.avatar.isValid)
                throw new ArgumentException("RagdollBuilder needs an Animator with a valid humanoid Avatar.", nameof(source));
            settings ??= new RagdollBuildSettings();

            var defs = PartDefs(source, settings);
            foreach (var d in defs)
            {
                d.transform = source.GetBoneTransform(d.bone);
                if (d.transform == null) throw new ArgumentException($"Humanoid avatar is missing bone {d.bone}.");
            }

            var sourceT = source.transform;
            Vector3 up = sourceT.up, forward = sourceT.forward, right = sourceT.right;
            var skin = settings.fitToMesh ? CollectSkin(sourceT) : null;
            if (skin != null) AssignSkin(defs, skin, sourceT);

            // Hierarchy: Root / Target (the source), Root / Visual (stripped copy), Root / Ragdoll (bodies).
            var root = new GameObject(source.name + " (Active Ragdoll)");
            root.transform.SetPositionAndRotation(sourceT.position, sourceT.rotation);
            root.transform.SetParent(sourceT.parent, true);
            var visualGo = UnityEngine.Object.Instantiate(source.gameObject, sourceT.position, sourceT.rotation, root.transform);
            visualGo.name = "Visual";
            visualGo.transform.localScale = sourceT.localScale;
            sourceT.SetParent(root.transform, true);
            StripToVisuals(visualGo);
            var bodiesRoot = new GameObject("Ragdoll").transform;
            bodiesRoot.SetParent(root.transform, false);

            // Character size from the target pose (and the skin, which also covers big heads and ears).
            var head = source.GetBoneTransform(HumanBodyBones.Head);
            var lFoot = source.GetBoneTransform(HumanBodyBones.LeftFoot);
            float height = Mathf.Max(0.2f, Vector3.Dot(head.position - sourceT.position, up) * 1.12f);
            float groundY = Vector3.Dot(sourceT.position, up);
            if (Vector3.Dot(lFoot.position, up) < groundY) groundY = Vector3.Dot(lFoot.position, up) - height * 0.03f;
            if (skin != null)
            {
                float top = float.MinValue;
                foreach (var d in defs)
                    if (d.points != null)
                        foreach (var p in d.points) top = Mathf.Max(top, Vector3.Dot(p, up));
                if (top > groundY) height = Mathf.Max(height, top - groundY);
            }

            var bodies = new Dictionary<HumanBodyBones, Rigidbody>();
            var volumes = new Dictionary<HumanBodyBones, float>();
            bool allFitted = skin != null;
            foreach (var d in defs)
            {
                var bone = d.transform;
                var go = new GameObject(bone.name);
                go.transform.SetParent(bodiesRoot, false);
                go.transform.SetPositionAndRotation(bone.position, BodyRotation(d, source, up, forward));
                bool fitted = d.points != null && d.points.Count >= MinFitPoints &&
                              (IsTrunk(d) ? FitTrunk(d, defs, go.transform, source, settings.thickness)
                                          : FitCollider(d, go.transform, source, up, forward, groundY, settings.thickness));
                if (!fitted)
                {
                    allFitted = false;
                    AddCollider(d, go.transform, bone, source, up, forward, right, height, groundY, settings.thickness);
                }
                volumes[d.bone] = Volume(go.GetComponent<Collider>());
                var rb = go.AddComponent<Rigidbody>();
                rb.interpolation = RigidbodyInterpolation.Interpolate;
                bodies[d.bone] = rb;
            }
            AssignMasses(defs, bodies, volumes, allFitted && settings.massFromVolume, settings);

            foreach (var d in defs)
            {
                if (d.parent == HumanBodyBones.LastBone) continue;
                var body = bodies[d.bone];
                var t = body.transform;
                var j = t.gameObject.AddComponent<ConfigurableJoint>();
                j.connectedBody = bodies[d.parent];
                j.autoConfigureConnectedAnchor = false;
                j.anchor = Vector3.zero;
                j.connectedAnchor = j.connectedBody.transform.InverseTransformPoint(t.position);
                j.xMotion = j.yMotion = j.zMotion = ConfigurableJointMotion.Locked;
                j.enableCollision = false;
                j.enablePreprocessing = false;
                j.projectionMode = JointProjectionMode.PositionAndRotation;
                j.projectionDistance = Mathf.Max(0.005f, height * 0.012f);
                j.projectionAngle = 5f;

                // Joint frame: secondary axis along the limb, primary axis so that a positive rotation of the
                // body about it is flexion (the limb end moves in the flexion direction).
                Vector3 limb = LimbDirection(d, source, up, forward);
                Vector3 flex = Vector3.ProjectOnPlane(FlexionDirection(d.joint, up, forward), limb);
                if (flex.sqrMagnitude < 1e-6f) flex = Vector3.ProjectOnPlane(forward, limb);
                if (flex.sqrMagnitude < 1e-6f) flex = Vector3.ProjectOnPlane(up, limb);
                Vector3 axis = Vector3.Cross(limb, flex.normalized).normalized;
                j.axis = t.InverseTransformDirection(axis);
                j.secondaryAxis = t.InverseTransformDirection(limb);

                if (settings.jointLimits && Limits.TryGetValue(d.joint, out var lim))
                {
                    if (!settings.oneWayHinges && (d.joint == Joint.Knee || d.joint == Joint.Elbow)) lim.y = lim.x;
                    j.angularXMotion = j.angularYMotion = j.angularZMotion = ConfigurableJointMotion.Limited;
                    // PhysX measures the joint angle opposite to the body's rotation about the axis,
                    // so flexion (positive body rotation) is bounded by the low limit.
                    j.lowAngularXLimit = new SoftJointLimit { limit = -lim.x };
                    j.highAngularXLimit = new SoftJointLimit { limit = lim.y };
                    j.angularYLimit = new SoftJointLimit { limit = Mathf.Clamp(lim.z, 3f, 177f) };
                    j.angularZLimit = new SoftJointLimit { limit = Mathf.Clamp(lim.w, 3f, 177f) };
                }
                else j.angularXMotion = j.angularYMotion = j.angularZMotion = ConfigurableJointMotion.Free;
                j.rotationDriveMode = RotationDriveMode.Slerp;
            }

            // Configure while inactive so that, in play mode, Awake only runs once everything is set.
            bool wasActive = root.activeSelf;
            root.SetActive(false);
            var ragdoll = root.AddComponent<ActiveRagdoll>();
            ragdoll.Target = sourceT;
            ragdoll.TargetAnimator = source;
            ragdoll.PhysicalRoot = bodiesRoot;
            ragdoll.VisualRoot = visualGo.transform;
            if (settings.profile != null) ragdoll.Profile = settings.profile;
            var problems = ragdoll.AutoMap();
            foreach (var p in problems) Debug.LogWarning("[RagdollBuilder] " + p, ragdoll);
            if (settings.fitToMesh && skin == null && source.GetComponentInChildren<SkinnedMeshRenderer>(true) != null)
                Debug.LogWarning("[RagdollBuilder] Could not read the skinned mesh; used human proportions. Enable Read/Write on the model to fit it.", ragdoll);
            root.SetActive(wasActive);
            return ragdoll;
        }

        // Segment masses for human proportions: Winter, Biomechanics and Motor Control of Human Movement (2009), table 4.1.
        static List<PartDef> PartDefs(Animator source, RagdollBuildSettings s)
        {
            HumanBodyBones chest = HumanBodyBones.LastBone;
            foreach (var c in ChestCandidates)
                if (source.GetBoneTransform(c) != null) { chest = c; break; }
            bool hasSpine = source.GetBoneTransform(HumanBodyBones.Spine) != null;
            int torso = Mathf.Clamp(s.torsoBodies, 1, 3);
            if (chest == HumanBodyBones.LastBone) torso = 1;

            var defs = new List<PartDef>();
            HumanBodyBones top;
            if (torso >= 3 && chest != HumanBodyBones.Spine && hasSpine)
            {
                defs.Add(new PartDef { bone = HumanBodyBones.Hips, shape = Shape.Box, mass = 0.142f });
                defs.Add(new PartDef { bone = HumanBodyBones.Spine, parent = HumanBodyBones.Hips, shape = Shape.Box, joint = Joint.Spine, mass = 0.139f });
                defs.Add(new PartDef { bone = chest, parent = HumanBodyBones.Spine, shape = Shape.Box, joint = Joint.Spine, mass = 0.216f });
                top = chest;
            }
            else if (torso >= 2)
            {
                defs.Add(new PartDef { bone = HumanBodyBones.Hips, shape = Shape.Box, mass = 0.142f });
                defs.Add(new PartDef { bone = chest, parent = HumanBodyBones.Hips, shape = Shape.Box, joint = Joint.Spine, mass = 0.355f });
                top = chest;
            }
            else
            {
                defs.Add(new PartDef { bone = HumanBodyBones.Hips, shape = Shape.Box, mass = 0.497f, wholeTrunk = true });
                top = HumanBodyBones.Hips;
            }
            defs.Add(new PartDef { bone = HumanBodyBones.Head, parent = top, shape = Shape.Sphere, joint = Joint.Neck, mass = 0.081f });

            foreach (bool left in new[] { true, false })
            {
                var upperArm = left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm;
                var lowerArm = left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm;
                var hand = left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand;
                var upperLeg = left ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg;
                var lowerLeg = left ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg;
                var foot = left ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot;
                defs.Add(new PartDef { bone = upperArm, parent = top, toward = lowerArm, shape = Shape.Capsule, joint = Joint.Shoulder, mass = 0.028f, radius = 0.032f });
                defs.Add(new PartDef { bone = lowerArm, parent = upperArm, toward = hand, shape = Shape.Capsule, joint = Joint.Elbow, mass = s.includeHands ? 0.016f : 0.022f, radius = 0.026f });
                if (s.includeHands)
                    defs.Add(new PartDef { bone = hand, parent = lowerArm, shape = Shape.Capsule, joint = Joint.Wrist, mass = 0.006f, radius = 0.022f, optional = true });
                defs.Add(new PartDef { bone = upperLeg, parent = HumanBodyBones.Hips, toward = lowerLeg, shape = Shape.Capsule, joint = Joint.Hip, mass = 0.100f, radius = 0.05f });
                defs.Add(new PartDef { bone = lowerLeg, parent = upperLeg, toward = foot, shape = Shape.Capsule, joint = Joint.Knee, mass = 0.0465f, radius = 0.036f });
                defs.Add(new PartDef { bone = foot, parent = lowerLeg, shape = Shape.Box, joint = Joint.Ankle, mass = 0.0145f, optional = true });
            }
            return defs;
        }

        // World-space skin points by the bone that weighs most on each vertex. Uses the mesh with the most vertices,
        // so separate accessory meshes (eyes, ears, tails, hair) don't inflate the bodies.
        static Dictionary<Transform, List<Vector3>> CollectSkin(Transform root)
        {
            SkinnedMeshRenderer main = null;
            foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (smr.sharedMesh != null && (main == null || smr.sharedMesh.vertexCount > main.sharedMesh.vertexCount)) main = smr;
            if (main == null) return null;
            var mesh = main.sharedMesh;
            if (!mesh.isReadable && Application.isPlaying && !Application.isEditor) return null;

            var baked = new Mesh();
            try
            {
                main.BakeMesh(baked, true);
                var verts = baked.vertices;
                var weights = mesh.boneWeights;
                var bones = main.bones;
                if (verts.Length == 0 || weights.Length != verts.Length) return null;
                var toWorld = Matrix4x4.TRS(main.transform.position, main.transform.rotation, Vector3.one);
                var result = new Dictionary<Transform, List<Vector3>>();
                for (int i = 0; i < verts.Length; i++)
                {
                    int bi = weights[i].boneIndex0;
                    if (bi < 0 || bi >= bones.Length || bones[bi] == null) continue;
                    if (!result.TryGetValue(bones[bi], out var list)) result[bones[bi]] = list = new List<Vector3>();
                    list.Add(toWorld.MultiplyPoint3x4(verts[i]));
                }
                return result.Count > 0 ? result : null;
            }
            catch (Exception)
            {
                return null;
            }
            finally
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(baked);
                else UnityEngine.Object.DestroyImmediate(baked);
            }
        }

        // Each skin point goes to the nearest simulated bone at or above its bone. Limb ends without any skin of
        // their own (e.g. end bones used as hands or feet) get no body; the limb above them ends the chain.
        static void AssignSkin(List<PartDef> defs, Dictionary<Transform, List<Vector3>> skin, Transform root)
        {
            bool Owns(Transform bone)
            {
                foreach (var kv in skin)
                    if (kv.Value.Count > 0 && kv.Key.IsChildOf(bone)) return true;
                return false;
            }
            defs.RemoveAll(d => d.optional && !Owns(d.transform));

            var byTransform = new Dictionary<Transform, PartDef>();
            foreach (var d in defs) byTransform[d.transform] = d;
            var hips = defs[0];
            foreach (var kv in skin)
            {
                var owner = hips;
                for (var t = kv.Key; t != null && t != root; t = t.parent)
                    if (byTransform.TryGetValue(t, out var d)) { owner = d; break; }
                owner.points ??= new List<Vector3>();
                owner.points.AddRange(kv.Value);
            }
        }

        static Quaternion BodyRotation(PartDef d, Animator source, Vector3 up, Vector3 forward)
        {
            var bone = d.transform;
            switch (d.shape)
            {
                case Shape.Box:
                    // Boxes are aligned with their body. Trunk boxes follow the character, feet stand level on the
                    // ground (foot bones usually point down at the toes).
                    return d.joint == Joint.Ankle
                        ? Quaternion.LookRotation(LimbDirection(d, source, up, forward), up)
                        : Quaternion.LookRotation(forward, up);
                case Shape.Capsule:
                {
                    // Turn the bone's nearest axis onto the limb so the capsule lies exactly along it.
                    Vector3 limb = CapsuleEnd(d, source, up, 1f) - bone.position;
                    if (limb.sqrMagnitude < 1e-8f) return bone.rotation;
                    Vector3 local = Quaternion.Inverse(bone.rotation) * limb;
                    int a = LargestAxis(local);
                    Vector3 axis = Vector3.zero;
                    axis[a] = Mathf.Sign(local[a]);
                    return Quaternion.FromToRotation(bone.rotation * axis, limb.normalized) * bone.rotation;
                }
                default:
                    return bone.rotation;
            }
        }

        static Vector3 CapsuleEnd(PartDef d, Animator source, Vector3 up, float height)
        {
            var src = d.transform;
            if (d.toward != HumanBodyBones.LastBone && source.GetBoneTransform(d.toward) != null) return source.GetBoneTransform(d.toward).position;
            if (d.joint == Joint.Wrist)
            {
                Vector3 dir = HandDirection(source, d.bone);
                if (dir.sqrMagnitude > 1e-8f) return src.position + dir * 1.8f;
            }
            return src.position - up * height * 0.2f;
        }

        static bool FitCollider(PartDef d, Transform t, Animator source, Vector3 up, Vector3 forward, float groundY, float thickness)
        {
            var pts = d.points;
            switch (d.shape)
            {
                case Shape.Capsule:
                {
                    Vector3 a = d.transform.position;
                    Vector3 end = CapsuleEnd(d, source, up, 1f);
                    float length = Vector3.Distance(a, end);
                    if (length < 1e-4f) return false;
                    Vector3 u = (end - a) / length;
                    var along = new List<float>(pts.Count);
                    var radial = new List<float>(pts.Count);
                    foreach (var p in pts)
                    {
                        float s = Vector3.Dot(p - a, u);
                        along.Add(s);
                        radial.Add((p - a - u * s).magnitude);
                    }
                    float radius = Mathf.Clamp(Percentile(radial, 0.8f) * thickness, length * 0.05f, length);
                    float s0 = Mathf.Max(Percentile(along, 0.02f), -radius);
                    float s1 = Percentile(along, 0.98f);
                    if (s1 - s0 < 1e-4f) return false;
                    // A stubby part (paw, short limb) becomes a sphere within its extent rather than poking out of it.
                    radius = Mathf.Min(radius, (s1 - s0) * 0.5f);
                    Vector3 localAxis = t.InverseTransformDirection(u);
                    int axis = LargestAxis(localAxis);
                    var cap = t.gameObject.AddComponent<CapsuleCollider>();
                    cap.direction = axis;
                    cap.radius = radius;
                    cap.height = Mathf.Max(s1 - s0, radius * 2f);
                    cap.center = t.InverseTransformPoint(a + u * (s0 + s1) * 0.5f);
                    return true;
                }
                case Shape.Sphere:
                {
                    Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
                    var xs = new List<float>(pts.Count); var ys = new List<float>(pts.Count); var zs = new List<float>(pts.Count);
                    foreach (var p in pts) { xs.Add(p.x); ys.Add(p.y); zs.Add(p.z); }
                    Vector3 c = new Vector3(Mid(xs), Mid(ys), Mid(zs));
                    var dist = new List<float>(pts.Count);
                    foreach (var p in pts) dist.Add((p - c).magnitude);
                    var sph = t.gameObject.AddComponent<SphereCollider>();
                    // The median distance fits wide or tall heads better than the outermost points.
                    sph.radius = Percentile(dist, 0.6f) * thickness;
                    sph.center = t.InverseTransformPoint(c);
                    return sph.radius > 1e-4f;
                }
                default:
                {
                    var xs = new List<float>(pts.Count); var ys = new List<float>(pts.Count); var zs = new List<float>(pts.Count);
                    foreach (var p in pts)
                    {
                        Vector3 l = t.InverseTransformPoint(p);
                        xs.Add(l.x); ys.Add(l.y); zs.Add(l.z);
                    }
                    float x0 = Percentile(xs, 0.03f), x1 = Percentile(xs, 0.97f);
                    float y0 = Percentile(ys, 0.03f), y1 = Percentile(ys, 0.97f);
                    float z0 = Percentile(zs, 0.03f), z1 = Percentile(zs, 0.97f);
                    if (d.joint == Joint.Ankle)
                    {
                        // The sole rests on the ground, and the box stops just past the ball of the foot so the foot
                        // rolls over its front edge at heel-off (the toes are animated only).
                        y0 = Mathf.Min(Percentile(ys, 0.005f), t.InverseTransformPoint(t.position + up * (groundY - Vector3.Dot(t.position, up))).y);
                        var toes = source.GetBoneTransform(d.bone == HumanBodyBones.LeftFoot ? HumanBodyBones.LeftToes : HumanBodyBones.RightToes);
                        if (toes != null) z1 = Mathf.Min(z1, t.InverseTransformPoint(toes.position).z + (z1 - z0) * 0.08f);
                    }
                    Vector3 size = new Vector3(x1 - x0, y1 - y0, z1 - z0);
                    if (size.x < 1e-4f || size.y < 1e-4f || size.z < 1e-4f) return false;
                    var box = t.gameObject.AddComponent<BoxCollider>();
                    box.center = new Vector3(x0 + x1, y0 + y1, z0 + z1) * 0.5f;
                    box.size = d.joint == Joint.Ankle ? new Vector3(size.x * thickness, size.y, size.z) : size * thickness;
                    return true;
                }
            }
        }

        static bool IsTrunk(PartDef d) => d.shape == Shape.Box && d.joint != Joint.Ankle;

        // A trunk box spans from its bone to the next trunk bone up (the top one to the neck), and is as wide and
        // deep as the skin at those heights. Skin weights alone would give a spine weighted to a thin band a sliver
        // of a body, and a chest that carries the neck and shoulders far too much mass.
        static bool FitTrunk(PartDef d, List<PartDef> defs, Transform t, Animator source, float thickness)
        {
            var trunk = defs.FindAll(IsTrunk);
            int i = trunk.IndexOf(d);
            Transform next = i + 1 < trunk.Count ? trunk[i + 1].transform : null;
            next ??= source.GetBoneTransform(HumanBodyBones.Neck) ?? source.GetBoneTransform(HumanBodyBones.Head);
            var own = new List<float>(d.points.Count);
            foreach (var p in d.points) own.Add(t.InverseTransformPoint(p).y);
            float bottom = i == 0 ? Percentile(own, 0.03f) : 0f;
            float top = next != null ? t.InverseTransformPoint(next.position).y : Percentile(own, 0.97f);
            if (i == trunk.Count - 1) top = Mathf.Max(top, Mathf.Min(Percentile(own, 0.97f), top + (top - bottom) * 0.25f));
            if (top - bottom < 1e-3f) return false;

            var xs = new List<float>(); var zs = new List<float>();
            foreach (var part in trunk)
            {
                if (part.points == null) continue;
                foreach (var p in part.points)
                {
                    Vector3 l = t.InverseTransformPoint(p);
                    if (l.y < bottom || l.y > top) continue;
                    xs.Add(l.x);
                    zs.Add(l.z);
                }
            }
            if (xs.Count < MinFitPoints) return false;
            float x0 = Percentile(xs, 0.03f), x1 = Percentile(xs, 0.97f);
            float z0 = Percentile(zs, 0.03f), z1 = Percentile(zs, 0.97f);
            if (x1 - x0 < 1e-4f || z1 - z0 < 1e-4f) return false;
            var box = t.gameObject.AddComponent<BoxCollider>();
            box.center = new Vector3(x0 + x1, bottom + top, z0 + z1) * 0.5f;
            box.size = new Vector3((x1 - x0) * thickness, top - bottom, (z1 - z0) * thickness);
            return true;
        }

        static float Mid(List<float> v) => (Percentile(v, 0.03f) + Percentile(v, 0.97f)) * 0.5f;

        static float Percentile(List<float> v, float q)
        {
            if (v.Count == 0) return 0f;
            var s = new List<float>(v);
            s.Sort();
            return s[Mathf.Clamp(Mathf.RoundToInt(q * (s.Count - 1)), 0, s.Count - 1)];
        }

        static float Volume(Collider c)
        {
            switch (c)
            {
                case BoxCollider b: return Mathf.Abs(b.size.x * b.size.y * b.size.z);
                case SphereCollider s: return 4f / 3f * Mathf.PI * s.radius * s.radius * s.radius;
                case CapsuleCollider cap:
                {
                    float r = cap.radius, h = Mathf.Max(0f, cap.height - 2f * r);
                    return Mathf.PI * r * r * h + 4f / 3f * Mathf.PI * r * r * r;
                }
                default: return 0f;
            }
        }

        // Masses from human proportions, or from collider volume (uniform density) when asked for and every body was
        // fitted to the skin. Then connected bodies are kept within maxMassRatio of each other, which PhysX needs
        // for stable joint chains (a light paw under a heavy head would otherwise jitter and stretch).
        static void AssignMasses(List<PartDef> defs, Dictionary<HumanBodyBones, Rigidbody> bodies, Dictionary<HumanBodyBones, float> volumes,
            bool fromVolume, RagdollBuildSettings settings)
        {
            var mass = new Dictionary<HumanBodyBones, float>();
            foreach (var d in defs) mass[d.bone] = Mathf.Max(1e-6f, fromVolume ? volumes[d.bone] : d.mass);
            float ratio = Mathf.Max(1f, settings.maxMassRatio);
            for (int pass = 0; pass < 4; pass++)
                foreach (var d in defs)
                {
                    if (d.parent == HumanBodyBones.LastBone) continue;
                    mass[d.bone] = Mathf.Max(mass[d.bone], mass[d.parent] / ratio);
                    mass[d.parent] = Mathf.Max(mass[d.parent], mass[d.bone] / ratio);
                }
            float sum = 0f;
            foreach (var m in mass.Values) sum += m;
            foreach (var d in defs) bodies[d.bone].mass = settings.totalMass * mass[d.bone] / sum;
        }

        static Vector3 LimbDirection(PartDef d, Animator source, Vector3 up, Vector3 forward)
        {
            var t = d.transform != null ? d.transform : source.GetBoneTransform(d.bone);
            switch (d.joint)
            {
                case Joint.Spine:
                case Joint.Neck:
                    return up;
                case Joint.Ankle:
                {
                    var toes = source.GetBoneTransform(d.bone == HumanBodyBones.LeftFoot ? HumanBodyBones.LeftToes : HumanBodyBones.RightToes);
                    Vector3 dir = toes != null ? Vector3.ProjectOnPlane(toes.position - t.position, up) : forward;
                    return dir.sqrMagnitude > 1e-6f ? dir.normalized : forward;
                }
                case Joint.Wrist:
                {
                    Vector3 dir = HandDirection(source, d.bone);
                    return dir.sqrMagnitude > 1e-6f ? dir.normalized : -up;
                }
                default:
                {
                    var next = d.toward != HumanBodyBones.LastBone ? source.GetBoneTransform(d.toward) : null;
                    Vector3 dir = next != null ? next.position - t.position : -up;
                    return dir.sqrMagnitude > 1e-6f ? dir.normalized : -up;
                }
            }
        }

        static Vector3 HandDirection(Animator source, HumanBodyBones hand)
        {
            var t = source.GetBoneTransform(hand);
            var middle = source.GetBoneTransform(hand == HumanBodyBones.LeftHand ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal);
            if (middle != null) return middle.position - t.position;
            var lower = source.GetBoneTransform(hand == HumanBodyBones.LeftHand ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
            return lower != null ? t.position - lower.position : Vector3.zero;
        }

        // Direction the far end of the limb moves when the joint flexes.
        static Vector3 FlexionDirection(Joint joint, Vector3 up, Vector3 forward)
        {
            switch (joint)
            {
                case Joint.Knee: return -forward; // shin swings back
                case Joint.Ankle: return up;      // toes up (dorsiflexion)
                case Joint.Wrist: return -up;     // towards the palm (T-pose, palms down)
                default: return forward;          // spine, neck, hip, shoulder and elbow bend forward
            }
        }

        static void AddCollider(PartDef d, Transform t, Transform src, Animator source,
            Vector3 up, Vector3 forward, Vector3 right, float height, float groundY, float thickness)
        {
            switch (d.shape)
            {
                case Shape.Capsule:
                {
                    Vector3 end = CapsuleEnd(d, source, up, height);
                    Vector3 local = t.InverseTransformVector(end - src.position);
                    int axis = LargestAxis(local);
                    float length = local.magnitude;
                    var cap = t.gameObject.AddComponent<CapsuleCollider>();
                    cap.direction = axis;
                    cap.radius = Mathf.Min(height * d.radius * thickness, length * 0.45f);
                    cap.height = Mathf.Max(length, cap.radius * 2f);
                    Vector3 center = Vector3.zero;
                    center[axis] = local[axis] * 0.5f;
                    cap.center = center;
                    break;
                }
                case Shape.Sphere:
                {
                    var sph = t.gameObject.AddComponent<SphereCollider>();
                    float r = height * 0.065f * thickness;
                    sph.radius = r;
                    sph.center = t.InverseTransformVector(up * r * 0.8f);
                    break;
                }
                default:
                {
                    Vector3 center, size; // size along right, up, forward (world metres)
                    if (d.bone == HumanBodyBones.Hips)
                    {
                        var l = source.GetBoneTransform(HumanBodyBones.LeftUpperLeg).position;
                        var r = source.GetBoneTransform(HumanBodyBones.RightUpperLeg).position;
                        var spineT = source.GetBoneTransform(HumanBodyBones.Spine);
                        float w = Vector3.Distance(l, r) * 1.7f;
                        float bottom = Mathf.Min(Vector3.Dot(l - src.position, up), 0f) - height * 0.02f;
                        float top = spineT != null ? Mathf.Max(Vector3.Dot(spineT.position - src.position, up), height * 0.04f) : height * 0.1f;
                        var trunkTop = source.GetBoneTransform(HumanBodyBones.Neck) ?? source.GetBoneTransform(HumanBodyBones.Head);
                        if (d.wholeTrunk && trunkTop != null) top = Mathf.Max(top, Vector3.Dot(trunkTop.position - src.position, up));
                        size = new Vector3(w, top - bottom, height * 0.11f) * thickness;
                        center = src.position + up * (top + bottom) * 0.5f;
                    }
                    else if (d.joint == Joint.Spine)
                    {
                        // Torso segment: from this bone up to the next simulated/structural bone.
                        var la = source.GetBoneTransform(HumanBodyBones.LeftUpperArm).position;
                        var ra = source.GetBoneTransform(HumanBodyBones.RightUpperArm).position;
                        float shoulders = Vector3.Distance(la, ra);
                        Transform topBone = d.bone == HumanBodyBones.Spine
                            ? (source.GetBoneTransform(HumanBodyBones.Chest) ?? source.GetBoneTransform(HumanBodyBones.UpperChest))
                            : null;
                        topBone ??= source.GetBoneTransform(HumanBodyBones.Neck) ?? source.GetBoneTransform(HumanBodyBones.Head);
                        float h = topBone != null ? Mathf.Max(Vector3.Dot(topBone.position - src.position, up), height * 0.06f) : height * 0.15f;
                        bool chest = d.bone != HumanBodyBones.Spine;
                        size = new Vector3(shoulders * (chest ? 0.95f : 0.75f), h, height * (chest ? 0.13f : 0.11f)) * thickness;
                        center = src.position + up * h * 0.5f;
                    }
                    else // foot: flat sole box from the heel to the ball of the foot, resting on the ground
                    {
                        bool left = d.bone == HumanBodyBones.LeftFoot;
                        var toes = source.GetBoneTransform(left ? HumanBodyBones.LeftToes : HumanBodyBones.RightToes);
                        Vector3 toe = toes != null ? toes.position : src.position + forward * height * 0.08f;
                        Vector3 dir = Vector3.ProjectOnPlane(toe - src.position, up);
                        if (dir.sqrMagnitude < 1e-6f) dir = forward * height * 0.08f;
                        Vector3 heel = src.position - dir.normalized * height * 0.035f;
                        // Ends just past the ball so the foot rolls over its front edge at heel-off; the toes are animated only.
                        Vector3 tip = toe + dir.normalized * height * 0.012f;
                        float ankle = Mathf.Max(Vector3.Dot(src.position, up) - groundY, height * 0.03f);
                        float len = Vector3.Distance(Vector3.ProjectOnPlane(heel, up), Vector3.ProjectOnPlane(tip, up));
                        Vector3 mid = (heel + tip) * 0.5f;
                        float midY = Vector3.Dot(mid, up);
                        center = mid + up * (groundY + ankle * 0.5f - midY);
                        Vector3 along = dir.normalized, across = Vector3.Cross(up, along).normalized;
                        var box = t.gameObject.AddComponent<BoxCollider>();
                        box.center = t.InverseTransformPoint(center);
                        Vector3 s = Vector3.zero;
                        AddExtent(ref s, t.InverseTransformVector(across * height * 0.06f * thickness));
                        AddExtent(ref s, t.InverseTransformVector(up * ankle));
                        AddExtent(ref s, t.InverseTransformVector(along * len));
                        box.size = s;
                        return;
                    }
                    var b = t.gameObject.AddComponent<BoxCollider>();
                    b.center = t.InverseTransformPoint(center);
                    Vector3 sz = Vector3.zero;
                    AddExtent(ref sz, t.InverseTransformVector(right * size.x));
                    AddExtent(ref sz, t.InverseTransformVector(up * size.y));
                    AddExtent(ref sz, t.InverseTransformVector(forward * size.z));
                    b.size = sz;
                    break;
                }
            }
        }

        static void AddExtent(ref Vector3 size, Vector3 localVec)
        {
            int a = LargestAxis(localVec);
            size[a] = Mathf.Max(size[a], Mathf.Abs(localVec.magnitude));
        }

        static int LargestAxis(Vector3 v)
        {
            float x = Mathf.Abs(v.x), y = Mathf.Abs(v.y), z = Mathf.Abs(v.z);
            return x >= y && x >= z ? 0 : (y >= z ? 1 : 2);
        }

        /// <summary>Removes everything from the visual copy except transforms and renderers.</summary>
        static void StripToVisuals(GameObject copy)
        {
            // Immediate so the copy is clean before the ragdoll is set up, also in play mode.
            void Kill(UnityEngine.Object o) => UnityEngine.Object.DestroyImmediate(o);
            foreach (var j in copy.GetComponentsInChildren<UnityEngine.Joint>(true)) Kill(j);
            foreach (var c in copy.GetComponentsInChildren<CharacterController>(true)) Kill(c);
            foreach (var rb in copy.GetComponentsInChildren<Rigidbody>(true)) Kill(rb);
            foreach (var c in copy.GetComponentsInChildren<Collider>(true)) Kill(c);
            foreach (var mb in copy.GetComponentsInChildren<MonoBehaviour>(true)) Kill(mb);
            foreach (var a in copy.GetComponentsInChildren<Animator>(true)) Kill(a);
        }
    }
}
