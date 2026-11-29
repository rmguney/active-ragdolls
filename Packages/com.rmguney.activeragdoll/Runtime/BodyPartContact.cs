using UnityEngine;

namespace ActiveRagdolls
{
    /// <summary>
    /// Added at runtime to each simulated body part; forwards collision impulses to its
    /// <see cref="ActiveRagdoll"/>.
    /// </summary>
    [AddComponentMenu("")]
    [DisallowMultipleComponent]
    public class BodyPartContact : MonoBehaviour
    {
        internal ActiveRagdoll owner;
        internal RagdollBone bone;

        void OnCollisionEnter(Collision collision)
        {
            if (owner != null) owner.HandleCollision(bone, collision);
        }
    }
}
