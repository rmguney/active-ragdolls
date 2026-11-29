using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace ActiveRagdolls.Tests
{
    public class ActiveRagdollTests
    {
        readonly List<Object> created = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in created) if (o != null) Object.Destroy(o);
            created.Clear();
        }

        ActiveRagdoll Spawn(System.Action<ActiveRagdollProfile> tweak = null, float mass = 70f, Vector3? at = null, bool ground = true)
        {
            if (ground) created.Add(TestHumanoid.CreateGround());
            var animator = TestHumanoid.Create(at ?? Vector3.zero);
            var profile = ScriptableObject.CreateInstance<ActiveRagdollProfile>();
            tweak?.Invoke(profile);
            created.Add(profile);
            var ragdoll = RagdollBuilder.Build(animator, new RagdollBuildSettings { totalMass = mass, profile = profile });
            created.Add(ragdoll.gameObject);
            return ragdoll;
        }

        static IEnumerator Seconds(float s)
        {
            float end = Time.time + s;
            while (Time.time < end) yield return new WaitForFixedUpdate();
        }

        static RagdollBone Bone(ActiveRagdoll r, HumanBodyBones b)
        {
            Assert.IsTrue(r.TryGetBone(b, out var bone), b.ToString());
            return bone;
        }

        static TargetSwinger SwingArms(ActiveRagdoll r)
        {
            var s = r.Target.gameObject.AddComponent<TargetSwinger>();
            // Shoulders swing ±45° up and down; elbows flex between 10° and 90° (within the joint limits).
            s.swings.Add((Bone(r, HumanBodyBones.LeftUpperArm).target, Vector3.forward, 0f, 45f));
            s.swings.Add((Bone(r, HumanBodyBones.RightUpperArm).target, Vector3.forward, 0f, -45f));
            s.swings.Add((Bone(r, HumanBodyBones.LeftLowerArm).target, Vector3.up, 50f, 40f));
            s.swings.Add((Bone(r, HumanBodyBones.RightLowerArm).target, Vector3.up, -50f, -40f));
            return s;
        }

        static float ArmError(ActiveRagdoll r)
        {
            float e = 0f;
            foreach (var hb in new[] { HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.RightLowerArm })
            {
                var b = Bone(r, hb);
                e += Quaternion.Angle(b.body.rotation, b.TargetRotation);
            }
            return e / 4f;
        }

        [UnityTest]
        public IEnumerator Builder_CreatesFlatBodiesWithAnthropometricMasses()
        {
            var r = Spawn(mass: 70f);
            yield return null;

            Assert.AreEqual(16, r.Bones.Count, "hips, spine, chest, head, 2x(upper arm, lower arm, hand, upper leg, lower leg, foot)");
            Assert.AreEqual(70f, r.Bones.Sum(b => b.body.mass), 0.01f);
            Assert.AreEqual(7.0f, Bone(r, HumanBodyBones.LeftUpperLeg).body.mass, 0.01f, "thigh = 10% of body mass (Winter)");
            Assert.AreEqual(5.67f, Bone(r, HumanBodyBones.Head).body.mass, 0.01f, "head and neck = 8.1%");
            Assert.IsEmpty(r.Validate(), string.Join("\n", r.Validate()));
            Assert.AreEqual(HumanBodyBones.Hips, r.RootBone.humanBone);
            Assert.IsNull(r.RootBone.joint, "the hips are held by pins, not a joint to the world");
            foreach (var b in r.Bones)
            {
                Assert.AreEqual(r.PhysicalRoot, b.body.transform.parent, $"{b.name}: bodies are a flat set");
                Assert.IsNotNull(b.visual, b.name);
                Assert.IsTrue(b.visual.IsChildOf(r.VisualRoot), b.name);
                Assert.IsNull(b.visual.GetComponent<Rigidbody>(), "the visible skeleton has no physics");
            }
            var arm = Bone(r, HumanBodyBones.LeftUpperArm);
            Assert.AreEqual(Bone(r, HumanBodyBones.Chest).body, arm.joint.connectedBody);
            Assert.AreEqual("Chest", arm.targetParent.name);
        }

        [UnityTest]
        public IEnumerator Builder_JointFramesBendTheAnatomicalWay()
        {
            var r = Spawn();
            yield return null;
            void Check(HumanBodyBones bone, HumanBodyBones end, Vector3 flexDir, float flex)
            {
                var b = Bone(r, bone);
                var j = b.joint;
                Vector3 axis = b.body.transform.TransformDirection(j.axis);
                Vector3 limb = Bone(r, end).body.position - b.body.position;
                Vector3 moved = Quaternion.AngleAxis(20f, axis) * limb - limb;
                Assert.Greater(Vector3.Dot(moved, flexDir), 0f, $"{bone}: positive rotation about the joint axis is flexion");
                Assert.AreEqual(-flex, j.lowAngularXLimit.limit, 0.01f, $"{bone}: flexion range");
            }
            Check(HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, Vector3.back, 140f);
            Check(HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, Vector3.back, 140f);
            Check(HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, Vector3.forward, 110f);
            Check(HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand, Vector3.forward, 145f);
            Assert.AreEqual(2f, Bone(r, HumanBodyBones.LeftLowerLeg).joint.highAngularXLimit.limit, 0.01f, "knees barely hyperextend");
        }

        [UnityTest]
        public IEnumerator JointMath_DriveReachesTargetInARotatedFrame()
        {
            var anchor = new GameObject("anchor").AddComponent<Rigidbody>();
            anchor.isKinematic = true;
            anchor.transform.SetPositionAndRotation(new Vector3(0, 5, 0), Quaternion.Euler(10, 70, 0));
            var child = GameObject.CreatePrimitive(PrimitiveType.Cube);
            created.Add(anchor.gameObject);
            created.Add(child);
            var anchorT = anchor.transform; // transform, not Rigidbody: the physics pose syncs at the next step
            child.transform.SetPositionAndRotation(anchorT.position + Vector3.down * 0.5f, anchorT.rotation * Quaternion.Euler(0, 0, 30));
            // Configure while inactive: the joint captures its start pose when it is created with its connected body.
            child.SetActive(false);
            var rb = child.AddComponent<Rigidbody>();
            rb.useGravity = false;
            var j = child.AddComponent<ConfigurableJoint>();
            j.connectedBody = anchor;
            j.xMotion = j.yMotion = j.zMotion = ConfigurableJointMotion.Locked;
            j.axis = new Vector3(0.2f, 0.1f, 1f);
            j.secondaryAxis = Vector3.right;
            j.rotationDriveMode = RotationDriveMode.Slerp;
            j.slerpDrive = JointMath.AccelerationDrive(400f, 40f);
            child.SetActive(true);
            Quaternion start = Quaternion.Inverse(anchorT.rotation) * child.transform.rotation;
            Quaternion frame = JointMath.JointFrame(j);
            Quaternion desired = Quaternion.Euler(25f, -40f, 15f);
            j.targetRotation = JointMath.TargetRotation(frame, desired, start);
            yield return Seconds(2f);
            Quaternion achieved = Quaternion.Inverse(anchorT.rotation) * child.transform.rotation;
            Assert.Less(Quaternion.Angle(desired, achieved), 1f);

            // Target angular velocity: with a pure damper the body spins at the requested relative velocity.
            j.slerpDrive = JointMath.AccelerationDrive(0f, 200f);
            Vector3 wanted = new Vector3(0f, 1.5f, 0f);
            j.targetAngularVelocity = JointMath.TargetAngularVelocity(frame, wanted);
            yield return Seconds(0.5f);
            Vector3 localSpin = Quaternion.Inverse(child.transform.rotation) * rb.angularVelocity;
            Assert.Less((localSpin - wanted).magnitude, 0.15f, $"spin {localSpin}");
        }

        [UnityTest]
        public IEnumerator Passive_FallsAtGravityAndRestsCrumpled()
        {
            var r = Spawn(p => p.autoGetUp = false, at: new Vector3(0, 3f, 0));
            r.MuscleWeight = 0f;
            r.PinWeight = 0f;
            var knee = Bone(r, HumanBodyBones.LeftLowerLeg);
            Quaternion kneeStart = Quaternion.Inverse(Bone(r, HumanBodyBones.LeftUpperLeg).body.rotation) * knee.body.rotation;
            yield return new WaitForFixedUpdate();
            var hips = r.RootBone.body;
            float v0 = hips.GetVelocity().y;
            for (int i = 0; i < 15; i++) yield return new WaitForFixedUpdate();
            float dv = hips.GetVelocity().y - v0;
            Assert.AreEqual(Physics.gravity.y * 15 * Time.fixedDeltaTime, dv, 0.05f * Mathf.Abs(Physics.gravity.y * 15 * Time.fixedDeltaTime), "free fall at g");

            float minKnee = float.MaxValue;
            float end = Time.time + 4f;
            while (Time.time < end)
            {
                Quaternion local = Quaternion.Inverse(Bone(r, HumanBodyBones.LeftUpperLeg).body.rotation) * knee.body.rotation;
                Quaternion delta = Quaternion.Inverse(kneeStart) * local;
                delta.ToAngleAxis(out float ang, out Vector3 ax);
                if (ang > 180f) ang -= 360f;
                float flexion = ang * Vector3.Dot(ax, knee.joint.axis.normalized);
                minKnee = Mathf.Min(minKnee, flexion);
                yield return new WaitForFixedUpdate();
            }
            Assert.Less(hips.position.y, 0.4f, "lies on the ground");
            var fastest = r.Bones.OrderByDescending(b => b.body.GetVelocity().magnitude).First();
            Assert.Less(fastest.body.GetVelocity().magnitude, 0.5f, $"at rest (fastest: {fastest.name})");
            Assert.Greater(minKnee, -8f, "the knee never bent backwards");
        }

        [UnityTest]
        public IEnumerator Stands_StillWithoutJitter()
        {
            var r = Spawn();
            yield return Seconds(3f);
            Assert.AreEqual(RagdollState.Following, r.State);
            Assert.Less(r.PoseDistance, 0.06f, "hips stay on the animated hips");
            Assert.Less(r.PoseAngle, 5f);
            float maxSpin = 0f, maxSpeed = 0f;
            string spinner = "", mover = "";
            float end = Time.time + 1f;
            while (Time.time < end)
            {
                foreach (var b in r.Bones)
                {
                    float w = b.body.angularVelocity.magnitude, v = b.body.GetVelocity().magnitude;
                    if (w > maxSpin) { maxSpin = w; spinner = b.name; }
                    if (v > maxSpeed) { maxSpeed = v; mover = b.name; }
                }
                yield return new WaitForFixedUpdate();
            }
            Assert.Less(maxSpin, 0.3f, $"no jitter (rad/s), worst: {spinner}");
            Assert.Less(maxSpeed, 0.1f, $"no drift (m/s), worst: {mover}");
        }

        [UnityTest]
        public IEnumerator Muscles_TrackMovingAnimation_FeedForwardHelps()
        {
            // Full-stiffness arms: this is about the feed-forward, not the default (softer, swaying) arm tuning.
            void StiffArms(ActiveRagdollProfile p)
            {
                for (int i = 0; i < p.groups.Length; i++)
                    if (p.groups[i].group == BodyGroup.Arm || p.groups[i].group == BodyGroup.Hand) { p.groups[i].stiffness = 1f; p.groups[i].damping = 1f; }
            }
            var with = Spawn(StiffArms);
            var without = Spawn(p => { StiffArms(p); p.velocityFeedForward = false; }, at: new Vector3(3, 0, 0), ground: false);
            SwingArms(with);
            SwingArms(without);
            yield return Seconds(1f);
            float eWith = 0f, eWithout = 0f;
            int n = 0;
            float end = Time.time + 2f;
            while (Time.time < end)
            {
                eWith += ArmError(with);
                eWithout += ArmError(without);
                n++;
                yield return new WaitForFixedUpdate();
            }
            eWith /= n;
            eWithout /= n;
            Debug.Log($"arm tracking error: {eWith:F2} deg with feed-forward, {eWithout:F2} without");
            Assert.Less(eWith, 10f, "arms follow a 1 Hz, ±45° swing");
            Assert.Less(eWith, eWithout, "feeding the animated velocity forward reduces lag");
        }

        [UnityTest]
        public IEnumerator Drives_AreMassIndependent()
        {
            var light = Spawn(mass: 35f);
            var heavy = Spawn(mass: 140f, at: new Vector3(3, 0, 0), ground: false);
            SwingArms(light);
            SwingArms(heavy);
            yield return Seconds(1f);
            float eLight = 0f, eHeavy = 0f;
            float end = Time.time + 2f;
            while (Time.time < end)
            {
                eLight += ArmError(light);
                eHeavy += ArmError(heavy);
                yield return new WaitForFixedUpdate();
            }
            Assert.AreEqual(eLight, eHeavy, eLight * 0.2f + 1f, "same profile, same response at any mass");
        }

        [UnityTest]
        public IEnumerator SmallHit_UnpinsLocallyAndRecovers()
        {
            var r = Spawn();
            yield return Seconds(1f);
            var forearm = Bone(r, HumanBodyBones.LeftLowerArm);
            r.ApplyImpulse(forearm, Vector3.back * 6f);
            yield return new WaitForFixedUpdate();
            Assert.Less(forearm.PinState, 0.5f, "hit part loses its pin");
            Assert.Greater(Bone(r, HumanBodyBones.Chest).PinState, forearm.PinState, "neighbours lose less");
            Assert.Greater(Bone(r, HumanBodyBones.RightLowerArm).PinState, 0.9f, "far parts are barely touched");
            Assert.AreEqual(RagdollState.Following, r.State, "a small hit does not stagger");
            yield return Seconds(1.5f);
            Assert.Greater(forearm.PinState, 0.95f, "regained");
            Assert.AreEqual(RagdollState.Following, r.State);
        }

        [UnityTest]
        public IEnumerator Impulses_StaggerOrKnockDown()
        {
            var r = Spawn(p => p.autoGetUp = false);
            yield return Seconds(1f);

            r.ApplyImpulse(HumanBodyBones.Chest, Vector3.back * 10f);
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(RagdollState.Following, r.State, "small push is absorbed");

            r.ApplyImpulse(HumanBodyBones.Chest, Vector3.back * 40f);
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(RagdollState.Staggering, r.State);
            yield return Seconds(2.5f);
            Assert.AreEqual(RagdollState.Following, r.State, "recovers from a stagger");

            r.ApplyImpulse(HumanBodyBones.Chest, Vector3.back * 150f);
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(RagdollState.Fallen, r.State);
        }

        [UnityTest]
        public IEnumerator LegHits_TripPastTripSpeed([Values(0.8f, 1.2f)] float ofTripSpeed)
        {
            var r = Spawn(p => { p.autoGetUp = false; p.knockDownSpeed = 100f; });
            yield return Seconds(1f);
            float impulse = r.Profile.tripSpeed * r.TotalMass * ofTripSpeed;
            r.ApplyImpulse(HumanBodyBones.LeftLowerLeg, Vector3.back * impulse * 0.5f);
            r.ApplyImpulse(HumanBodyBones.RightLowerLeg, Vector3.back * impulse * 0.5f);
            yield return new WaitForFixedUpdate();
            if (ofTripSpeed > 1f) Assert.AreEqual(RagdollState.Fallen, r.State, "legs swept past the trip speed trip it");
            else Assert.AreNotEqual(RagdollState.Fallen, r.State, "a smaller sweep does not trip it");
        }

        [UnityTest]
        public IEnumerator Fall_GoesLimpUnderGravity()
        {
            var r = Spawn(p => p.autoGetUp = false);
            yield return Seconds(0.5f);
            r.Fall();
            r.ApplyImpulse(HumanBodyBones.Chest, Vector3.back * 30f);
            yield return Seconds(3f);
            Assert.AreEqual(RagdollState.Fallen, r.State);
            Assert.Less(r.StatePinWeight, 0.01f);
            Assert.AreEqual(r.Profile.fallenMuscleWeight, r.StateMuscleWeight, 0.01f);
            Assert.Less(r.RootBone.body.position.y, 0.4f, "hips fell to the ground");
            Assert.IsFalse(r.CanMove);
        }

        [UnityTest]
        public IEnumerator GetUp_ReturnsToFollowing_WithoutYanking()
        {
            var r = Spawn(p => { p.minFallenTime = 0.5f; p.maxFallenTime = 2f; });
            var states = new List<RagdollState>();
            r.StateChanged += (_, s) => states.Add(s);
            yield return Seconds(0.5f);
            r.ApplyImpulse(HumanBodyBones.Chest, Vector3.back * 150f);
            r.Fall();
            float maxRise = 0f;
            var trace = new System.Text.StringBuilder();
            float end = Time.time + 9f, next = 0f;
            while (Time.time < end)
            {
                if (r.State == RagdollState.GettingUp) maxRise = Mathf.Max(maxRise, r.RootBone.body.GetVelocity().y);
                if (Time.time >= next) { next = Time.time + 0.2f; trace.Append($"{Time.time:F1}:{r.State.ToString()[0]}:{r.RootBone.body.position.y:F2}/{r.PoseAngle:F0} "); }
                yield return new WaitForFixedUpdate();
            }
            Debug.Log("GETUP TRACE " + trace);
            {
                var root = r.RootBone;
                Vector3 bu = root.body.rotation * Vector3.up, tu = root.TargetRotation * Vector3.up;
                Vector3 bf = Vector3.ProjectOnPlane(root.body.rotation * Vector3.forward, Vector3.up), tf = Vector3.ProjectOnPlane(root.TargetRotation * Vector3.forward, Vector3.up);
                var sb = new System.Text.StringBuilder($"GETUP END tilt={Vector3.Angle(bu, tu):F1} yaw={Vector3.SignedAngle(tf, bf, Vector3.up):F1} ");
                foreach (var b in r.Bones) sb.Append($"{b.name}:{Vector3.Distance(b.body.position, b.TargetPosition):F2}/{Quaternion.Angle(b.body.rotation, b.TargetRotation):F0} ");
                Debug.Log(sb.ToString());
            }
            CollectionAssert.AreEqual(new[] { RagdollState.Fallen, RagdollState.GettingUp, RagdollState.Following }, states.GetRange(0, Mathf.Min(3, states.Count)));
            Assert.AreEqual(RagdollState.Following, r.State);
            Assert.Less(r.PoseDistance, 0.15f);
            Assert.Greater(r.RootBone.body.position.y, 0.85f, "stood back up");
            Assert.Less(maxRise, 2.5f, "rises gradually instead of being yanked up (m/s)");
        }

        [UnityTest]
        public IEnumerator GetUp_DoesNotLoopWhenBlocked()
        {
            var r = Spawn(p => { p.minFallenTime = 0.5f; p.maxFallenTime = 1.5f; p.getUpDuration = 1f; p.getUpTimeout = 1f; });
            var states = new List<RagdollState>();
            r.StateChanged += (_, s) => states.Add(s);
            yield return Seconds(0.5f);
            r.ApplyImpulse(HumanBodyBones.Chest, Vector3.back * 150f);
            r.Fall();
            yield return Seconds(1f);
            // A low slab over the fallen body keeps every get-up from reaching the pose.
            var lid = GameObject.CreatePrimitive(PrimitiveType.Cube);
            created.Add(lid);
            lid.transform.position = new Vector3(r.RootBone.body.position.x, 0.45f, r.RootBone.body.position.z);
            lid.transform.localScale = new Vector3(3f, 0.1f, 3f);
            int getUps = 0;
            float end = Time.time + 20f;
            while (Time.time < end && getUps < 2)
            {
                if (states.Count > 0 && states[states.Count - 1] == RagdollState.GettingUp) { getUps++; states.Add(RagdollState.Fallen); }
                yield return new WaitForFixedUpdate();
            }
            Assert.AreEqual(2, getUps, "two blocked get-ups");
            while (Time.time < end && r.State != RagdollState.Fallen) yield return new WaitForFixedUpdate();
            Object.Destroy(lid);
            var after = new List<RagdollState>();
            r.StateChanged += (_, s) => after.Add(s);
            end = Time.time + 10f;
            while (Time.time < end && r.State != RagdollState.Following) yield return new WaitForFixedUpdate();
            yield return Seconds(1f);
            Assert.AreEqual(RagdollState.Following, r.State, "after two failed get-ups the body is put back on its feet");
            Assert.AreEqual(RagdollState.Following, after[0], "the third attempt stands it up on the spot instead of trying again");
            Assert.Less(r.PoseDistance, 0.15f);
            Assert.Less(r.PoseAngle, 15f);
        }

        [UnityTest]
        public IEnumerator RotationOnlyPins_DropFromHeightAndNeverGetUp()
        {
            var r = Spawn(p =>
            {
                p.groups = ActiveRagdollProfile.DefaultGroups();
                for (int i = 0; i < p.groups.Length; i++) p.groups[i].pinPosition = 0f;
            }, at: new Vector3(0, 3f, 0));
            var states = new List<RagdollState>();
            r.StateChanged += (_, s) => states.Add(s);
            yield return Seconds(4f);
            Assert.IsFalse(r.HoldsPosition);
            Assert.Less(r.RootBone.body.position.y, r.RootBone.TargetPosition.y - 2f, "nothing holds the body in the air");
            CollectionAssert.DoesNotContain(states, RagdollState.GettingUp);
        }

        [UnityTest]
        public IEnumerator MuscleWeights_ScaleAccelerationDrives()
        {
            var r = Spawn();
            yield return Seconds(0.2f);
            var thigh = Bone(r, HumanBodyBones.LeftUpperLeg);
            Assert.IsTrue(thigh.joint.slerpDrive.useAcceleration);
            float full = thigh.joint.slerpDrive.positionSpring;
            float fullDamper = thigh.joint.slerpDrive.positionDamper;
            float omega = 2f * Mathf.PI * r.Profile.muscleFrequency;
            Assert.Greater(full, omega * omega, "the hip carries the whole leg, so it gets more than the base gain");

            r.MuscleWeight = 0.5f;
            r.SetBoneMuscle(HumanBodyBones.LeftUpperLeg, 0.5f);
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(full * 0.25f, thigh.joint.slerpDrive.positionSpring, full * 0.01f);
            Assert.AreEqual(fullDamper * 0.5f, thigh.joint.slerpDrive.positionDamper, fullDamper * 0.01f, "damping ratio is kept");
        }

        [UnityTest]
        public IEnumerator Mapping_PosesVisibleSkeleton()
        {
            var r = Spawn(p => p.autoGetUp = false);
            yield return Seconds(0.3f);
            r.Fall();
            r.ApplyImpulse(HumanBodyBones.Chest, Vector3.back * 30f);
            yield return Seconds(1.5f);
            yield return null; // a rendered frame, so LateUpdate ran after the last physics step
            foreach (var b in r.Bones)
                Assert.Less(Quaternion.Angle(b.body.transform.rotation, b.visual.rotation), 2f, $"{b.name} shows its body");
            Assert.Less(Vector3.Distance(r.RootBone.body.transform.position, r.RootBone.visual.position), 0.02f);
            var neck = r.VisualRoot.GetComponentsInChildren<Transform>().First(t => t.name == "Neck");
            var targetNeck = r.Target.GetComponentsInChildren<Transform>().First(t => t.name == "Neck");
            targetNeck.localRotation = Quaternion.Euler(0, 30, 0);
            yield return null;
            Assert.Less(Quaternion.Angle(neck.localRotation, targetNeck.localRotation), 0.1f, "bones without a body follow the animation");
        }

        [UnityTest]
        public IEnumerator Impacts_ReportHitsButNotFootsteps()
        {
            var r = Spawn();
            var hits = new List<(RagdollBone bone, float impulse)>();
            r.Impact += (b, i) => hits.Add((b, i));
            yield return Seconds(1.5f);
            Assert.IsEmpty(hits, "standing on the ground is not a hit");

            var ball = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            created.Add(ball);
            ball.transform.localScale = Vector3.one * 0.3f;
            ball.transform.position = Bone(r, HumanBodyBones.Chest).body.worldCenterOfMass + Vector3.forward * 2f;
            var rb = ball.AddComponent<Rigidbody>();
            rb.mass = 3f;
            rb.useGravity = false;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            rb.SetVelocity(Vector3.back * 15f);
            yield return Seconds(0.5f);
            Assert.IsNotEmpty(hits, "a thrown ball is a hit");
            Assert.IsTrue(hits.Any(h => h.bone.group == BodyGroup.Spine || h.bone.group == BodyGroup.Arm || h.bone.group == BodyGroup.Hand));
        }

        [UnityTest]
        public IEnumerator Builder_WorksOnPrefixedBoneNames()
        {
            created.Add(TestHumanoid.CreateGround());
            var animator = TestHumanoid.Create(new Vector3(5, 0, 0), "rig:");
            var r = RagdollBuilder.Build(animator);
            created.Add(r.gameObject);
            yield return null;
            Assert.AreEqual(16, r.Bones.Count);
            Assert.IsEmpty(r.Validate());
            Assert.AreEqual("rig:Head", Bone(r, HumanBodyBones.Head).target.name);
        }
    }
}
