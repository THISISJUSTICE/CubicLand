using System;
using UnityEngine;

namespace Commar.CubicLand.Cube
{
    [RequireComponent(typeof(GolemCore))]
    public class GolemGroundSensor : MonoBehaviour, IGroundSensor
    {
        private IGolemObject _golemObject;
        private GolemGroundSupportTracker _groundSupportTracker;
        private GolemGroundDistanceProbe _groundDistanceProbe;

        private bool _needIgnoreGround;
        private (double time, float impulse)? _landing;

        public bool IsGrounded => _groundSupportTracker != null && _groundSupportTracker.IsGrounded;
        public Collider GroundedCollider => _groundSupportTracker?.GroundedCollider;
        public Rigidbody GroundedRigidbody => _groundSupportTracker?.GroundedRigidbody;

        public event Action OnGrounded;

        private void Awake()
        {
            _golemObject = GetComponent<IGolemObject>();
            _groundSupportTracker = new GolemGroundSupportTracker(_golemObject, this);
        }

        private void OnDisable()
        {
            _needIgnoreGround = false;
            ClearGroundState();
        }

        private void OnCollisionEnter(Collision collision)
        {
            UpdateSupportCollision(collision);
        }

        private void OnCollisionStay(Collision collision)
        {
            if (_needIgnoreGround)
            {
                Rigidbody rigidbody = _golemObject?.Rigidbody;
                if (rigidbody != null && rigidbody.linearVelocity.y > 0f)
                    return;

                _needIgnoreGround = false;
            }

            UpdateSupportCollision(collision);
        }

        private void OnCollisionExit(Collision collision)
        {
            _groundSupportTracker.RemoveCollision(collision);
        }

        public void Initialize(IGolemGeometryProvider geometryProvider)
        {
            _groundDistanceProbe = new GolemGroundDistanceProbe(_golemObject, geometryProvider, this);
        }

        public bool GetGroundDistance(out float distance)
        {
            return _groundDistanceProbe.GetGroundDistance(out distance);
        }

        public float GetSupportYOffset(float offset, float previousScaleRatio)
        {
            return _groundDistanceProbe.GetSupportYOffset(offset, previousScaleRatio);
        }

        /// <summary>
        /// 마지막 착지의 수직 충격량과 경과 시간(초)을 한 번만 반환함.
        /// 발판을 벗어난 뒤 조회한 기록도 폐기하여 이후 착지에 사용되지 않게 함.
        /// </summary>
        public bool TryConsumeLandingImpact(out float impulse, out float elapsed)
        {
            ClearLandingImpact();
            if (!_landing.HasValue || !IsGrounded)
            {
                impulse = elapsed = 0f;
                return false;
            }

            impulse = _landing.Value.impulse;
            elapsed = (float)(Time.fixedTimeAsDouble - _landing.Value.time);
            return true;
        }

        public void ClearLandingImpact()
        {
            _landing = null;
        }

        public void NotifyAirborne()
        {
            _needIgnoreGround = true;
            ClearGroundState();
        }

        /// <summary>
        /// 새로 접지된 경우에만 충돌 쌍의 합산 충격량을 지지 법선 쪽으로 맞춰 수직 성분을 기록함.
        /// 착지 알림 중에도 기록을 소비하거나 무효화할 수 있도록 먼저 저장함.
        /// </summary>
        private void UpdateSupportCollision(Collision collision)
        {
            if (!_groundSupportTracker.UpdateCollision(collision, out Vector3 supportNormal))
                return;

            _needIgnoreGround = false;
            Vector3 impulse = collision.impulse;
            if (Vector3.Dot(impulse, supportNormal) < 0f)
                impulse = -impulse;
            _landing = (Time.fixedTimeAsDouble, Mathf.Max(0f, impulse.y));
            OnGrounded?.Invoke();
        }

        private void ClearGroundState()
        {
            ClearLandingImpact();
            _groundSupportTracker?.Clear();
            _groundDistanceProbe?.Clear();
        }
    }
}