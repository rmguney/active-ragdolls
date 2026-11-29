using System.Collections.Generic;
using UnityEngine;

namespace ActiveRagdolls.Tests
{
    /// <summary>Animates target bones with a sine swing, before the ragdoll reads them each physics step.</summary>
    [DefaultExecutionOrder(-100)]
    public class TargetSwinger : MonoBehaviour
    {
        public List<(Transform bone, Vector3 axis, float offset, float amplitude)> swings = new List<(Transform, Vector3, float, float)>();
        public float frequency = 1f;
        readonly List<Quaternion> rest = new List<Quaternion>();

        void Start()
        {
            foreach (var s in swings) rest.Add(s.bone.localRotation);
        }

        void FixedUpdate()
        {
            if (rest.Count != swings.Count) return;
            float k = Mathf.Sin(2f * Mathf.PI * frequency * Time.fixedTime);
            for (int i = 0; i < swings.Count; i++)
                swings[i].bone.localRotation = rest[i] * Quaternion.AngleAxis(swings[i].offset + swings[i].amplitude * k, swings[i].axis);
        }
    }
}
