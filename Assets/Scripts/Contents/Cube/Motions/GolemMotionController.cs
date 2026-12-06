using System.Collections;
using UnityEngine;

namespace Commar.CubicLand.Cube
{
    internal class GolemMotionController : IGolemMotionController, ICubeMotionAdjuster, IOnEnablable
    {
        private const float MOVE_JUMP_HEIGHT = CubeConfig.CUBE_BASE_LENGTH * 0.5f;

        private readonly IGolemObject _golemObject;
        private readonly IGroundSensor _groundSensor;
        private readonly GolemMotionMotor _motionMotor;
        private readonly GolemRotationAcceleration _rotationAcceleration;
        private readonly GolemRotationRoutine _rotationRoutine;

        private Coroutine _coroutine;
        private bool _isChargeReleasing = false;

        private bool _hasMovedJumping;

        public GolemMoveState MoveState { get; private set; }
        public bool IsStun { get; private set; }
        public bool IsAirborne => !_groundSensor.IsGrounded;
        public IGolemGeometryProvider GeometryProvider => _motionMotor;

        internal GolemMotionController(IGolemObject golemObject, IGroundSensor groundSensor)
        {
            _golemObject = golemObject;
            _motionMotor = new GolemMotionMotor(golemObject);
            _groundSensor = groundSensor;
            _rotationAcceleration = new GolemRotationAcceleration();
            _rotationRoutine = new GolemRotationRoutine(golemObject, groundSensor, _motionMotor, _rotationAcceleration);

            _groundSensor.OnGrounded += OnGrounded;
            golemObject.AddUnityRoutine(this);
        }

        public void OnEnable()
        {
            _rotationAcceleration.Reset();
            _coroutine = null;
            _hasMovedJumping = false;
            _motionMotor.OnEnable();

            SetIdleState();
            IsStun = false;
        }

        public bool Move(Direction direction)
        {
            if (IsStun || MoveState != GolemMoveState.Idle || _coroutine != null)
                return false;

            if (IsAirborne)
            {
                if (_golemObject.Rigidbody.linearVelocity.y > 0f && !_hasMovedJumping)
                {
                    _hasMovedJumping = true;
                    StartCoroutine(MoveInAirCoroutine(direction));
                    return true;
                }

                StartCoroutine(TumbleCoroutine(direction), true);
                return true;
            }
            else
            {
                bool isRoll = direction != Direction.Front
                    || _rotationAcceleration.CanContinue(GolemRotationType.Roll, direction, Time.fixedTimeAsDouble);
                StartCoroutine(MoveCoroutine(direction, isRoll), isRoll);
                return true;
            }
        }

        public bool Rotate(bool isRight)
        {
            if (IsStun || MoveState != GolemMoveState.Idle || _coroutine != null)
                return false;

            Direction direction = Direction.Right;
            if (!isRight)
                direction = Direction.Left;

            StartCoroutine(RotateCoroutine(direction), true);
            return true;
        }

        public bool StartJumpCharge()
        {
            if (IsStun || MoveState != GolemMoveState.Idle || _coroutine != null)
                return false;

            StartCoroutine(StartJumpChargeCoroutine());
            return true;
        }

        public bool ReleaseJump()
        {
            if (MoveState != GolemMoveState.Charging || _isChargeReleasing)
                return false;

            StopCurrentCoroutine();
            StartCoroutine(ReleaseJumpCoroutine());
            return true;
        }

        public void ApplyKnockback(Vector3 impulse)
        {
            impulse = CubeUtil.GetValidKnockbackImpulse(impulse, _golemObject.Rigidbody.mass);
            if (impulse.magnitude <= 0f)
                return;

            bool wasCharging = MoveState == GolemMoveState.Charging;

            StopCurrentCoroutine();
            SetStunState();

            _golemObject.Rigidbody.ClearVelocity();
            SetMotionConstraints(false, true);
            _golemObject.Rigidbody.AddForce(impulse, ForceMode.Impulse);
            if (impulse.y > 0f)
                _groundSensor.NotifyAirborne();

            StartCoroutine(HandleKnockback(wasCharging));
        }

        public void NormalizePose()
        {
            StopCurrentCoroutine();
            StartCoroutine(NormalizePoseCoroutine());
        }

        // 전방도 같은 Roll의 연속성이 유지되면 구르기를 선택하며, 비회전 이동은 기존 점프 이동을 사용함.
        private IEnumerator MoveCoroutine(Direction direction, bool isRoll)
        {
            MoveState = GolemMoveState.Moving;

            if (!isRoll)
            {
                _golemObject.Rigidbody.useGravity = false;
                SetMotionConstraints(false, true);

                float velocity = CubeUtil.CalculateLiftForce(_golemObject.Rigidbody, MOVE_JUMP_HEIGHT) / _golemObject.Rigidbody.mass;
                float duration = velocity / Mathf.Abs(Physics.gravity.y) * CubeConfig.GolemJumpMoveTimeMultiplier;

                yield return _motionMotor.MoveWithJump(direction, duration, MOVE_JUMP_HEIGHT);
            }
            else
                yield return _rotationRoutine.Roll(direction);

            SetIdleState();
            CompleteCurrentCoroutine();
        }

        private IEnumerator MoveInAirCoroutine(Direction direction)
        {
            float gravity = Physics.gravity.y;

            MoveState = GolemMoveState.Moving;

            SetMotionConstraints(false, true);

            float baseVelocity = CubeUtil.CalculateLiftForce(_golemObject.Rigidbody, MOVE_JUMP_HEIGHT) / _golemObject.Rigidbody.mass;
            float baseDuration = baseVelocity / Mathf.Abs(gravity) * CubeConfig.GolemJumpMoveTimeMultiplier;
            float velocityRatio = Mathf.Max(1f, _golemObject.Rigidbody.linearVelocity.y / baseVelocity);
            float duration = baseDuration * Mathf.Pow(velocityRatio, CubeConfig.GolemJumpMoveTimeExponent);
            duration = Mathf.Clamp(duration, CubeConfig.GolemMinMoveTime, CubeConfig.GolemMaxMoveTime);

            yield return _motionMotor.Move(direction, duration);

            SetIdleState();
            CompleteCurrentCoroutine();
        }

        /// <summary>
        /// 공중 Roll의 실행 수명을 관리하며, 착지 전환을 포함한 전체 동작이 정상 완료된 뒤에만 Idle로 돌아감.
        /// </summary>
        private IEnumerator TumbleCoroutine(Direction direction)
        {
            MoveState = GolemMoveState.Moving;
            yield return _rotationRoutine.Tumble(direction);
            SetIdleState();
            CompleteCurrentCoroutine();
        }

        private IEnumerator RotateCoroutine(Direction direction)
        {
            IEnumerator rotation = _rotationRoutine.Rotate(direction);
            MoveState = GolemMoveState.Moving;
            yield return rotation;
            SetIdleState();
            CompleteCurrentCoroutine();
        }

        private IEnumerator StartJumpChargeCoroutine()
        {
            MoveState = GolemMoveState.Charging;
            SetMotionConstraints(true, true);
            yield return _motionMotor.ChargeJump();
            CompleteCurrentCoroutine();
        }

        private IEnumerator ReleaseJumpCoroutine()
        {
            _isChargeReleasing = true;

            SetMotionConstraints(true, true);

            if (_motionMotor.ReleaseJumpForce())
                _groundSensor.NotifyAirborne();

            yield return _motionMotor.RestoreScale();

            SetIdleState();
            CompleteCurrentCoroutine();

            _isChargeReleasing = false;
        }

        private IEnumerator HandleKnockback(bool wasCharging)
        {
            yield return YieldCache.WaitForFixedUpdate;

            float waitTime = CubeUtil.CalculateKnockbackTime(_golemObject.Rigidbody.linearVelocity, _golemObject.Rigidbody.mass);

            if (wasCharging)
            {
                if (_motionMotor.ReleaseJumpForce())
                    _groundSensor.NotifyAirborne();

                float restoreStartTime = Time.time;
                yield return _motionMotor.RestoreScale();
                waitTime -= Time.time - restoreStartTime;
            }

            if (waitTime > 0f)
                yield return GlobalRoot.Instance.YieldCache.GetWaitForSeconds(waitTime);

            _golemObject.Rigidbody.ClearVelocity();

            yield return NormalizePoseInternal();
            CompleteCurrentCoroutine();
        }

        private IEnumerator NormalizePoseCoroutine()
        {
            yield return NormalizePoseInternal();
            CompleteCurrentCoroutine();
        }

        private IEnumerator NormalizePoseInternal()
        {
            SetStunState();
            SetMotionConstraints(false, false);

            yield return CubeUtil.NormalizePoseCoroutine(_golemObject.Rigidbody);

            IsStun = false;
            SetIdleState();
        }

        private void OnGrounded()
        {
            _rotationAcceleration.ResetAirRotationTime();
            _hasMovedJumping = false;
        }

        private void StopCurrentCoroutine()
        {
            _rotationAcceleration.Reset();
            if (_coroutine != null)
                _golemObject.StopCoroutine(_coroutine);

            _coroutine = null;
        }

        private void StartCoroutine(IEnumerator coroutine, bool isRotation = false)
        {
            if (!isRotation)
                _rotationAcceleration.Reset();
            _coroutine = _golemObject.StartCoroutine(coroutine);
        }

        private void CompleteCurrentCoroutine()
        {
            _coroutine = null;
        }

        private void SetIdleState()
        {
            MoveState = GolemMoveState.Idle;
            _golemObject.SetAttackMode(false);
            _golemObject.Rigidbody.useGravity = true;
            SetMotionConstraints(true, true);
        }

        private void SetStunState()
        {
            IsStun = true;
            SetIdleState();
        }

        private void SetMotionConstraints(bool isFreezePosition, bool isFreezeRotation)
        {
            _golemObject.Rigidbody.FreezePositionXZ(isFreezePosition);
            _golemObject.Rigidbody.FreezeRotation(isFreezeRotation);
        }
    }
}