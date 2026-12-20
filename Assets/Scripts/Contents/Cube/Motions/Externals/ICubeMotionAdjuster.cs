using UnityEngine;

namespace Commar.CubicLand.Cube
{
    public interface ICubeMotionAdjuster
    {
        internal bool RegisterContact(Collider other);
        internal void UnregisterContact(Collider other);
        internal void ClearContacts();

        public void ReceiveContactImpulse(GameObject source, Vector3 impulse);
        public void ApplyKnockback(Vector3 impulse);
        public void NormalizePose();
    }
}