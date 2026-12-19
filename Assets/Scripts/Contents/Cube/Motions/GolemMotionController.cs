using System.Collections;
using UnityEngine;

namespace Commar.CubicLand.Cube
{
    internal class GolemMotionController : IGolemMotionController, ICubeMotionAdjuster, IOnEnablable
    {
        private enum MoveAction
        {
            GroundMove,
            AirMove,
            GroundRoll,
            Tumble
        }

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

            MoveAction action = SelectMoveAction(direction);
            switch (action)
            {
                case MoveAction.GroundMove:
                    StartCoroutine(MoveCoroutine(direction));
                    break;
                case MoveAction.AirMove:
                    _hasMovedJumping = true;
                    StartCoroutine(MoveInAirCoroutine(direction));
                    break;
                case MoveAction.GroundRoll:
                    StartCoroutine(RollCoroutine(direction), true);
                    break;
                case MoveAction.Tumble:
                    StartCoroutine(TumbleCoroutine(direction), true);
                    break;
            }

            return true;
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

            _groundSensor.ClearLandingImpact();
            bool wasCharging = MoveState == GolemMoveState.Charging;

            StopCurrentCoroutine();
            SetStunState();

            _golemObject.Rigidbody.ClearVelocityKeepVertical();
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

        /// <summary>
        /// 입력 허용 여부를 확인한 뒤 호출하며, 현재 상태를 읽어 이동 종류만 반환함.
        /// 공중에서는 미사용 상태의 상승 이동만 AirMove이고 나머지는 Tumble임.
        /// 지상 전방은 같은 방향 Roll의 연속성이 있을 때만 구르며, 상태나 가속을 변경하지 않음.
        /// </summary>
        private MoveAction SelectMoveAction(Direction direction)
        {
            if (IsAirborne)
            {
                if (_golemObject.Rigidbody.linearVelocity.y > 0f && !_hasMovedJumping)
                    return MoveAction.AirMove;

                return MoveAction.Tumble;
            }

            if (direction != Direction.Front
                || _rotationAcceleration.CanContinue(GolemRotationType.Roll, direction, Time.fixedTimeAsDouble))
                return MoveAction.GroundRoll;

            return MoveAction.GroundMove;
        }

        private IEnumerator MoveCoroutine(Direction direction)
        {
            MoveState = GolemMoveState.Moving;
            _golemObject.Rigidbody.useGravity = false;
            SetMotionConstraints(false, true);

            float velocity = CubeUtil.CalculateLiftForce(_golemObject.Rigidbody, MOVE_JUMP_HEIGHT) / _golemObject.Rigidbody.mass;
            float duration = velocity / Mathf.Abs(Physics.gravity.y) * CubeConfig.GolemJumpMoveTimeMultiplier;

            yield return _motionMotor.MoveWithJump(direction, duration, MOVE_JUMP_HEIGHT);

            SetIdleState();
            CompleteCurrentCoroutine();
        }

        private IEnumerator RollCoroutine(Direction direction)
        {
            MoveState = GolemMoveState.Moving;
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
            yield return _motionMotor.ChargeJump(ConsumeLandingChargeTimeRatio());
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

            float waitTime = CubeUtil.CalculateKnockbackTime(_golemObject.Rigidbody.linearVelocity);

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

            _golemObject.Rigidbody.ClearVelocityKeepVertical();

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
            if (IsStun)
                _groundSensor.ClearLandingImpact();
        }

        /// <summary>
        /// 새 차지가 시작될 때만 착지 기록을 소비함. 한 칸 높이로 도약하는 데 필요한 충격량을
        /// 최대 강도로 보고, 남은 유효 시간 비율의 제곱만큼 차지 시간 단축 효과를 적용함.
        /// </summary>
        private float ConsumeLandingChargeTimeRatio()
        {
            if (!_groundSensor.TryConsumeLandingImpact(out float impulse, out float elapsed))
                return 1f;

            float duration = CubeConfig.GolemLandingChargeBonusTime;
            if (elapsed >= duration || impulse <= 0f)
                return 1f;

            float fullImpulse = CubeUtil.CalculateLiftForce(_golemObject.Rigidbody, CubeConfig.CUBE_BASE_LENGTH);
            float strength = Mathf.Clamp01(impulse / fullImpulse);
            float remaining = 1f - elapsed / duration;
            float speedBonus = CubeConfig.GolemLandingChargeMaxSpeedBonus * strength * remaining * remaining;

            return 1f / (1f + speedBonus);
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