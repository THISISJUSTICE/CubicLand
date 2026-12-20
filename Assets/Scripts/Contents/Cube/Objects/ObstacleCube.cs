using System.Collections;
using UnityEngine;

namespace Commar.CubicLand.Cube
{
    [RequireComponent(typeof(CubeObject), typeof(Rigidbody))]
    public class ObstacleCube : MonoBehaviour, ICubeMotionAdjuster
    {
        private readonly CubeContactTracker _contacts = new CubeContactTracker();
        private ICubeCollisionHandler _cubeCollisionHandler;
        private Rigidbody _rigidbody;

        public CubeObject Cube { get; private set; }

        private void Awake()
        {
            Cube = GetComponent<CubeObject>();
            _rigidbody = GetComponent<Rigidbody>();
            Cube.onMassChanged += UpdateMass;
        }

        private void OnEnable()
        {
            SetMotionConstraints(true, true);
        }

        private void OnDisable()
        {
            _contacts.Clear();
        }

        private void OnDestroy()
        {
            Cube.onMassChanged -= UpdateMass;
        }

        private void OnCollisionEnter(Collision collision)
        {
            _cubeCollisionHandler.HandleCollisionEnter(gameObject, this, collision, false);
        }

        private void OnCollisionExit(Collision collision)
        {
            _cubeCollisionHandler?.HandleCollisionExit(this, collision.collider);
        }

        internal void Initialize(ICubeCollisionHandler cubeCollisionHandler)
        {
            _cubeCollisionHandler = cubeCollisionHandler;
        }

        bool ICubeMotionAdjuster.RegisterContact(Collider other)
        {
            return _contacts.Register(other);
        }
        void ICubeMotionAdjuster.UnregisterContact(Collider other) => _contacts.Unregister(other);

        void ICubeMotionAdjuster.ClearContacts() => _contacts.Clear();

        public void ReceiveContactImpulse(GameObject source, Vector3 impulse)
        {
            if (_contacts.IsTouching(source))
                ApplyKnockback(impulse);
        }

        public void ApplyKnockback(Vector3 impulse)
        {
            impulse = CubeUtil.GetValidKnockbackImpulse(impulse, Cube.Mass);
            if (impulse.magnitude <= 0f)
                return;

            StopAllCoroutines();
            SetMotionConstraints(false, true);
            _rigidbody.AddForce(impulse, ForceMode.Impulse);
            StartCoroutine(HandleKnockback());
        }

        public void NormalizePose()
        {
            StopAllCoroutines();
            StartCoroutine(NormalizePoseCoroutine());
        }

        private IEnumerator HandleKnockback()
        {
            yield return YieldCache.WaitForFixedUpdate;

            float waitTime = CubeUtil.CalculateKnockbackTime(_rigidbody.linearVelocity);
            if (waitTime > 0f)
                yield return GlobalRoot.Instance.YieldCache.GetWaitForSeconds(waitTime);

            _rigidbody.ClearVelocityKeepVertical();
            yield return NormalizePoseCoroutine();
        }

        private IEnumerator NormalizePoseCoroutine()
        {
            SetMotionConstraints(false, false);
            yield return CubeUtil.NormalizePoseCoroutine(_rigidbody);
            SetMotionConstraints(true, true);
        }

        private void SetMotionConstraints(bool isFreezePosition, bool isFreezeRotation)
        {
            _rigidbody.FreezePositionXZ(isFreezePosition);
            _rigidbody.FreezeRotation(isFreezeRotation);
        }

        private void UpdateMass()
        {
            _rigidbody.mass = Cube.Mass;
        }
    }
}