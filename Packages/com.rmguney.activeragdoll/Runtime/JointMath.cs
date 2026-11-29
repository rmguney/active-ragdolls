using UnityEngine;

namespace ActiveRagdolls
{
    /// <summary>
    /// Conversions between body-space rotations and <see cref="ConfigurableJoint"/> drive targets.
    /// <para>
    /// A ConfigurableJoint expresses its drive target in joint space, whose X axis is
    /// <see cref="ConfigurableJoint.axis"/> and Y axis is <see cref="ConfigurableJoint.secondaryAxis"/>
    /// (both in the jointed body's local space), and relative to the pose the joint had when it was
    /// created. PhysX reports joint rotations with the opposite sign of the transform rotation, so
    /// <see cref="ConfigurableJoint.targetRotation"/> and <see cref="ConfigurableJoint.targetAngularVelocity"/>
    /// hold the inverse of the wanted motion. The package tests check these conventions.
    /// </para>
    /// </summary>
    public static class JointMath
    {
        /// <summary>
        /// Rotation that maps joint-space vectors (X = axis, Y = secondary axis, Z = X × Y)
        /// into the jointed body's local space.
        /// </summary>
        public static Quaternion JointFrame(ConfigurableJoint joint)
        {
            Vector3 x = joint.axis.sqrMagnitude > 1e-8f ? joint.axis.normalized : Vector3.right;
            Vector3 z = Vector3.Cross(x, joint.secondaryAxis);
            if (z.sqrMagnitude < 1e-8f) z = Vector3.Cross(x, Mathf.Abs(x.y) < 0.9f ? Vector3.up : Vector3.forward);
            z.Normalize();
            Vector3 y = Vector3.Cross(z, x);
            return Quaternion.LookRotation(z, y);
        }

        /// <summary>
        /// Drive target for a joint configured in local space.
        /// <paramref name="desiredLocal"/> and <paramref name="startLocal"/> are the body's rotation relative
        /// to its connected body: the wanted one and the one when the joint was set up.
        /// The drive moves the body to <c>startLocal * J * inverse(target) * inverse(J)</c>, so
        /// <c>target = inverse(J) * inverse(desiredLocal) * startLocal * J</c>.
        /// </summary>
        public static Quaternion TargetRotation(Quaternion jointFrame, Quaternion desiredLocal, Quaternion startLocal)
        {
            return Quaternion.Inverse(jointFrame) * Quaternion.Inverse(desiredLocal) * startLocal * jointFrame;
        }

        /// <summary>
        /// Drive target angular velocity for a relative angular velocity given in the body's local space.
        /// </summary>
        public static Vector3 TargetAngularVelocity(Quaternion jointFrame, Vector3 localAngularVelocity)
        {
            return -(Quaternion.Inverse(jointFrame) * localAngularVelocity);
        }

        /// <summary>
        /// Slerp drive with acceleration-based gains, so a spring in 1/s² gives the same response for any mass.
        /// </summary>
        public static JointDrive AccelerationDrive(float spring, float damper, float maxForce = float.MaxValue)
        {
            return new JointDrive { positionSpring = spring, positionDamper = damper, maximumForce = maxForce, useAcceleration = true };
        }

        /// <summary>Shortest rotation from <paramref name="from"/> to <paramref name="to"/> as an axis × angle (radians) vector.</summary>
        public static Vector3 RotationError(Quaternion from, Quaternion to)
        {
            Quaternion d = to * Quaternion.Inverse(from);
            if (d.w < 0f) { d.x = -d.x; d.y = -d.y; d.z = -d.z; d.w = -d.w; }
            d.ToAngleAxis(out float angle, out Vector3 axis);
            if (float.IsNaN(axis.x) || float.IsInfinity(axis.x) || angle < 1e-4f) return Vector3.zero;
            if (angle > 180f) angle -= 360f;
            return axis * (angle * Mathf.Deg2Rad);
        }

        /// <summary>
        /// Stable PD (Tan, Liu and Turk 2011) acceleration towards a target, for a unit mass with
        /// natural frequency <paramref name="omega"/> (rad/s) and damping ratio <paramref name="zeta"/>.
        /// It uses the next step's predicted state, so it stays stable at any gain for a step of <paramref name="dt"/>.
        /// </summary>
        public static Vector3 StablePD(Vector3 error, Vector3 velocity, Vector3 velocityError, float omega, float zeta, float dt)
        {
            float kp = omega * omega;
            float kd = 2f * zeta * omega;
            return (kp * (error - velocity * dt) + kd * velocityError) / (1f + kd * dt + kp * dt * dt);
        }
    }
}
