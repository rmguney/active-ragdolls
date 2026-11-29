using UnityEngine;

namespace ActiveRagdolls
{
    /// <summary>Rigidbody API names that differ between Unity 2022.3 and Unity 6.</summary>
    public static class RigidbodyCompat
    {
        public static Vector3 GetVelocity(this Rigidbody body)
        {
#if UNITY_6000_0_OR_NEWER
            return body.linearVelocity;
#else
            return body.velocity;
#endif
        }

        public static void SetVelocity(this Rigidbody body, Vector3 value)
        {
#if UNITY_6000_0_OR_NEWER
            body.linearVelocity = value;
#else
            body.velocity = value;
#endif
        }
    }
}
