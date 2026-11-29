using UnityEngine;

namespace ActiveRagdolls
{
    /// <summary>
    /// Added at runtime to the feet; records when the foot last stood on something that is not part of
    /// its own ragdoll, so stance legs can get support gains.
    /// </summary>
    [AddComponentMenu("")]
    [DisallowMultipleComponent]
    public class FootContact : MonoBehaviour
    {
        internal ActiveRagdoll owner;
        internal float lastSupportTime = -1f;

        /// <summary>True if the foot touched supporting ground in the last physics steps.</summary>
        public bool Grounded => Time.fixedTime - lastSupportTime <= Time.fixedDeltaTime * 2.5f;

        void OnCollisionStay(Collision collision) => Record(collision);
        void OnCollisionEnter(Collision collision) => Record(collision);

        void Record(Collision collision)
        {
            if (owner == null || owner.IsOwnCollider(collision.collider)) return;
            for (int i = 0; i < collision.contactCount; i++)
                if (Vector3.Dot(collision.GetContact(i).normal, Vector3.up) > 0.5f) { lastSupportTime = Time.fixedTime; return; }
        }
    }
}
