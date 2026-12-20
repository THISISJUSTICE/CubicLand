using UnityEngine;

namespace Commar.CubicLand.Cube
{
    public interface ICubeCollisionHandler
    {
        public void HandleCollisionEnter(GameObject gameObject, ICubeMotionAdjuster motionAdjuster, Collision collision, bool isCompoundBody);
        public void HandleCollisionExit(ICubeMotionAdjuster motionAdjuster, Collider other);
    }
}