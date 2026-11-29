using NUnit.Framework;
using UnityEngine;

namespace ActiveRagdolls.Tests
{
    public class ProfileAndMappingTests
    {
        [Test]
        public void GroupsAndOverrides_MultiplyMuscleAndPin()
        {
            var p = ScriptableObject.CreateInstance<ActiveRagdollProfile>();
            p.groups = ActiveRagdollProfile.DefaultGroups();
            for (int i = 0; i < p.groups.Length; i++)
                if (p.groups[i].group == BodyGroup.Arm) p.groups[i].muscle = 0.5f;
            p.boneOverrides.Add(new ActiveRagdollProfile.BoneOverride { humanBone = HumanBodyBones.Head, muscleMultiplier = 0.5f, pinMultiplier = 0.25f });
            p.boneOverrides.Add(new ActiveRagdollProfile.BoneOverride { nameContains = "arm", muscleMultiplier = 2f, pinMultiplier = 3f });

            Assert.AreEqual(0.5f, p.MuscleMultiplier(new RagdollBone { name = "Head", humanBone = HumanBodyBones.Head, group = BodyGroup.Head }));
            Assert.AreEqual(0.25f, p.PinMultiplier(new RagdollBone { name = "Head", humanBone = HumanBodyBones.Head, group = BodyGroup.Head }));
            Assert.AreEqual(1f, p.MuscleMultiplier(new RagdollBone { name = "LeftForeArm", group = BodyGroup.Arm }), "group 0.5 x override 2");
            Assert.AreEqual(3f, p.PinMultiplier(new RagdollBone { name = "RightARM", group = BodyGroup.Arm }));
            Assert.AreEqual(1f, p.MuscleMultiplier(new RagdollBone { name = "Hips", humanBone = HumanBodyBones.Hips, group = BodyGroup.Hips }));
            Assert.IsTrue(p.PinsHipsPosition);
            Object.DestroyImmediate(p);
        }

        [Test]
        public void DefaultProfile_HasEveryGroup()
        {
            var p = ActiveRagdollProfile.CreateDefault();
            foreach (BodyGroup g in System.Enum.GetValues(typeof(BodyGroup)))
                Assert.AreEqual(g, p.Group(g).group);
            Assert.AreEqual(1f, p.Group(BodyGroup.Hips).pinPosition, "the hips are pinned by default");
            Object.DestroyImmediate(p);
        }

        [Test]
        public void StablePD_ConvergesForAnyGain()
        {
            // Unit mass on a line, explicit (symplectic) Euler like PhysX: a very stiff stable-PD gain must not explode.
            foreach (float omega in new[] { 5f, 50f, 500f })
            {
                float x = 1f, v = 0f, dt = 0.02f;
                for (int i = 0; i < 200; i++)
                {
                    float a = JointMath.StablePD(new Vector3(-x, 0, 0), new Vector3(v, 0, 0), new Vector3(-v, 0, 0), omega, 1f, dt).x;
                    v += a * dt;
                    x += v * dt;
                }
                Assert.Less(Mathf.Abs(x), 0.05f, $"omega {omega}");
            }
        }

        [Test]
        public void AutoMap_PairsBodiesByNameIgnoringPrefixes()
        {
            var root = new GameObject("Character");
            try
            {
                var target = new GameObject("Target").transform;
                target.SetParent(root.transform);
                var tHips = new GameObject("mixamorig:Hips").transform; tHips.SetParent(target);
                var tSpine = new GameObject("mixamorig:Spine").transform; tSpine.SetParent(tHips);
                var tChest = new GameObject("mixamorig:Chest").transform; tChest.SetParent(tSpine);
                target.gameObject.AddComponent<Animator>();

                var physical = new GameObject("Physical").transform;
                physical.SetParent(root.transform);
                var pHips = new GameObject("Hips").transform; pHips.SetParent(physical);
                var pSpine = new GameObject("Spine").transform; pSpine.SetParent(pHips);
                var pChest = new GameObject("Chest").transform; pChest.SetParent(pSpine);
                var hipsBody = pHips.gameObject.AddComponent<Rigidbody>();
                pChest.gameObject.AddComponent<Rigidbody>();
                var j = pChest.gameObject.AddComponent<ConfigurableJoint>();
                j.connectedBody = hipsBody;

                var ragdoll = root.AddComponent<ActiveRagdoll>();
                var problems = ragdoll.AutoMap();

                Assert.IsEmpty(problems, string.Join("\n", problems));
                Assert.AreEqual(physical, ragdoll.PhysicalRoot);
                Assert.AreEqual(target, ragdoll.Target);
                Assert.AreEqual(2, ragdoll.Bones.Count);
                Assert.IsTrue(ragdoll.TryGetBone(pChest.GetComponent<Rigidbody>(), out var chest));
                Assert.AreEqual(tChest, chest.target);
                Assert.AreEqual(tHips, chest.targetParent, "relative to the connected body's counterpart, not the parent (Spine)");
                Assert.AreEqual(pHips, ragdoll.RootBone.physical);
                Assert.IsEmpty(ragdoll.Validate());
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
