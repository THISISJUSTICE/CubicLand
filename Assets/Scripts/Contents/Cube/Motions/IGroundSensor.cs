using System;
using UnityEngine;

namespace Commar.CubicLand.Cube
{
    public interface IGroundSensor
    {
        public bool IsGrounded { get; }

        public Collider GroundedCollider { get; }
        public Rigidbody GroundedRigidbody { get; }

        public event Action OnGrounded;

        public bool GetGroundDistance(out float distance);
        public float GetSupportYOffset(float offset, float previousScaleRatio);
        public bool TryConsumeLandingImpact(out float impulse, out float elapsed);
        public void ClearLandingImpact();
        public void NotifyAirborne();
    }
}