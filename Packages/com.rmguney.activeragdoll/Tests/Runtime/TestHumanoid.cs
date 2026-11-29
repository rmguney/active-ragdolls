using System.Collections.Generic;
using UnityEngine;

namespace ActiveRagdolls.Tests
{
    /// <summary>Builds a minimal procedural humanoid (transforms + a generated Humanoid avatar) for tests.</summary>
    public static class TestHumanoid
    {
        // name, parent, local position (T-pose, Y up, Z forward; hips 1 m above the root)
        static readonly (string name, string parent, Vector3 pos)[] Skeleton =
        {
            ("Hips", null, new Vector3(0, 1f, 0)),
            ("Spine", "Hips", new Vector3(0, 0.12f, 0)),
            ("Chest", "Spine", new Vector3(0, 0.15f, 0)),
            ("Neck", "Chest", new Vector3(0, 0.22f, 0)),
            ("Head", "Neck", new Vector3(0, 0.08f, 0)),
            ("HeadTop", "Head", new Vector3(0, 0.2f, 0)),
            ("LeftUpperArm", "Chest", new Vector3(-0.18f, 0.18f, 0)),
            ("LeftLowerArm", "LeftUpperArm", new Vector3(-0.28f, 0, 0)),
            ("LeftHand", "LeftLowerArm", new Vector3(-0.25f, 0, 0)),
            ("RightUpperArm", "Chest", new Vector3(0.18f, 0.18f, 0)),
            ("RightLowerArm", "RightUpperArm", new Vector3(0.28f, 0, 0)),
            ("RightHand", "RightLowerArm", new Vector3(0.25f, 0, 0)),
            ("LeftUpperLeg", "Hips", new Vector3(-0.1f, -0.05f, 0)),
            ("LeftLowerLeg", "LeftUpperLeg", new Vector3(0, -0.43f, 0)),
            ("LeftFoot", "LeftLowerLeg", new Vector3(0, -0.42f, 0)),
            ("LeftToes", "LeftFoot", new Vector3(0, -0.06f, 0.13f)),
            ("RightUpperLeg", "Hips", new Vector3(0.1f, -0.05f, 0)),
            ("RightLowerLeg", "RightUpperLeg", new Vector3(0, -0.43f, 0)),
            ("RightFoot", "RightLowerLeg", new Vector3(0, -0.42f, 0)),
            ("RightToes", "RightFoot", new Vector3(0, -0.06f, 0.13f)),
        };

        public static Animator Create(Vector3 position, string prefix = "")
        {
            var root = new GameObject("TestHumanoid");
            var map = new Dictionary<string, Transform>();
            foreach (var (n, parent, pos) in Skeleton)
            {
                var t = new GameObject(prefix + n).transform;
                t.SetParent(parent == null ? root.transform : map[parent], false);
                t.localPosition = pos;
                map[n] = t;
            }

            var skeleton = new List<SkeletonBone>
            {
                new SkeletonBone { name = root.name, position = Vector3.zero, rotation = Quaternion.identity, scale = Vector3.one },
            };
            var human = new List<HumanBone>();
            foreach (var (n, _, pos) in Skeleton)
            {
                skeleton.Add(new SkeletonBone { name = prefix + n, position = pos, rotation = Quaternion.identity, scale = Vector3.one });
                if (n == "HeadTop") continue;
                var hb = new HumanBone { boneName = prefix + n, humanName = n };
                hb.limit.useDefaultValues = true;
                human.Add(hb);
            }

            var desc = new HumanDescription
            {
                human = human.ToArray(),
                skeleton = skeleton.ToArray(),
                upperArmTwist = 0.5f, lowerArmTwist = 0.5f, upperLegTwist = 0.5f, lowerLegTwist = 0.5f,
                armStretch = 0.05f, legStretch = 0.05f, feetSpacing = 0f, hasTranslationDoF = false,
            };
            var avatar = AvatarBuilder.BuildHumanAvatar(root, desc);
            avatar.name = "TestHumanoidAvatar";
            var animator = root.AddComponent<Animator>();
            animator.avatar = avatar;
            root.transform.position = position;
            return animator;
        }

        public static GameObject CreateGround()
        {
            var ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
            ground.name = "TestGround";
            ground.transform.localScale = new Vector3(40, 1, 40);
            ground.transform.position = new Vector3(0, -0.5f, 0);
            return ground;
        }
    }
}
