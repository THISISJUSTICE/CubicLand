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

        private readonly CubeContactTracker _contacts = new CubeContactTracker();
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
            _contacts.Clear();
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
                    StartCoroutine(MoveWithJumpCoroutine(direction));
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
            impulse = CubeUtil.GetValidKnockbackImpulse(impulse, _golemObject.Rigidbody.mass);
            if (impulse.magnitude <= 0f)
                return;

            _groundSensor.ClearLandingImpact();

            StopCurrentCoroutine();
            SetStunState();

            _golemObject.Rigidbody.ClearVelocityKeepVertical();
            SetMotionConstraints(false, true);
            _golemObject.Rigidbody.AddForce(impulse, ForceMode.Impulse);
            if (impulse.y > 0f)
                _groundSensor.NotifyAirborne();

            StartCoroutine(HandleKnockback());
        }

        public void NormalizePose()
        {
            StopCurrentCoroutine();
            StartCoroutine(NormalizePoseCoroutine());
        }

        private void OnGrounded()
        {
            _rotationAcceleration.ResetAirRotationTime();
            _hasMovedJumping = false;
            if (IsStun)
                _groundSensor.ClearLandingImpact();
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

        /// <summary>
        /// 최대 차지 후 발사하고 첫 물리 스텝에서 상승이 확인되면 공중 이동을 한 번만 시작함.
        /// 복구와 이동은 모두 물리 스텝만 대기하므로 같은 코루틴에서 함께 진행해 중단 시 둘 다 멈추게 함.
        /// 착지와 두 보간이 모두 끝나기 전에는 홀드 입력을 새 공중 동작으로 받지 않음.
        /// </summary>
        private IEnumerator MoveWithJumpCoroutine(Direction direction)
        {
            MoveState = GolemMoveState.Moving;
            SetMotionConstraints(true, true);
            yield return _motionMotor.ChargeJump(ConsumeLandingChargeTimeRatio(), _groundSensor.GetSupportYOffset,
                maxJumpHeight: CubeConfig.GOLEM_MIN_JUMP_HEIGHT);

            bool isLaunched = ReleaseJumpForce();
            IEnumerator restore = _motionMotor.RestoreScale();
            IEnumerator move = null;

            if (isLaunched)
            {
                // Impulse가 적용되기 전의 미세한 수직 속도를 상승으로 오인하지 않도록 한 스텝 진행함.
                if (!restore.MoveNext())
                    restore = null;
                yield return YieldCache.WaitForFixedUpdate;
                if (IsAirborne && _golemObject.Rigidbody.linearVelocity.y > 0f)
                {
                    _hasMovedJumping = true;
                    SetMotionConstraints(false, true);
                    move = _motionMotor.Move(direction, CalculateAirMoveDuration());
                }
            }

            while (restore != null || move != null)
            {
                if (restore != null && !restore.MoveNext())
                    restore = null;
                if (move != null && !move.MoveNext())
                {
                    move = null;
                    SetMotionConstraints(true, true);
                }
                if (restore != null || move != null)
                    yield return YieldCache.WaitForFixedUpdate;
            }

            while (IsAirborne)
                yield return YieldCache.WaitForFixedUpdate;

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
            MoveState = GolemMoveState.Moving;

            SetMotionConstraints(false, true);
            yield return _motionMotor.Move(direction, CalculateAirMoveDuration());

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
            yield return _motionMotor.ChargeJump(ConsumeLandingChargeTimeRatio(), _groundSensor.GetSupportYOffset);
            CompleteCurrentCoroutine();
        }

        private IEnumerator ReleaseJumpCoroutine()
        {
            _isChargeReleasing = true;

            SetMotionConstraints(true, true);

            ReleaseJumpForce();

            yield return _motionMotor.RestoreScale();

            SetIdleState();
            CompleteCurrentCoroutine();

            _isChargeReleasing = false;
        }

        /// <summary>
        /// 첫 물리 스텝 후 남은 차지량과 스케일을 각각 확인함. 연속 피격으로 복구가 중단돼도
        /// 이미 방출한 힘은 다시 적용하지 않고, 남은 스케일 복구 시간만 넉백 대기에서 차감함.
        /// </summary>
        private IEnumerator HandleKnockback()
        {
            yield return YieldCache.WaitForFixedUpdate;

            float waitTime = CubeUtil.CalculateKnockbackTime(_golemObject.Rigidbody.linearVelocity);

            if (_motionMotor.HasJumpCharge)
                ReleaseJumpForce();

            if (_motionMotor.NeedsScaleRestore)
            {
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

        /// <summary>
        /// XZ 거리와 상대 회전각으로 계산한 시간 중 긴 쪽에 맞춰 함께 보정하되, 최대 정규화 시간을 넘기지 않음.
        /// </summary>
        private IEnumerator NormalizePoseInternal()
        {
            SetStunState();
            SetMotionConstraints(false, false);

            Rigidbody rigidbody = _golemObject.Rigidbody;
            Vector3 startPosition = rigidbody.position;
            Quaternion startRotation = rigidbody.rotation;
            Vector3 targetPosition = CubeUtil.GetNormalizedPosition(startPosition);
            Quaternion targetRotation = CubeUtil.GetNormalizedRotation(startRotation);

            float maxTime = CubeConfig.MaxCubeNomalizeTime;
            float moveDuration = Vector3.Distance(startPosition, targetPosition) / CubeConfig.MaxCubeNomalizeDistance * maxTime;
            float rotateDuration = Quaternion.Angle(startRotation, targetRotation) / CubeConfig.MaxCubeNormalizeAngle * maxTime;
            float duration = Mathf.Min(Mathf.Max(moveDuration, rotateDuration), maxTime);

            yield return _motionMotor.MoveToPose(targetPosition, targetRotation, _groundSensor.IsGrounded, duration);

            IsStun = false;
            SetIdleState();
        }

        /// <summary>최소 점프 높이의 도약 속도를 기준으로 현재 상승 속도에 맞춰 한 칸 이동 시간(초)을 계산함.</summary>
        private float CalculateAirMoveDuration()
        {
            float gravity = Physics.gravity.y;
            float baseVelocity = CubeUtil.CalculateLiftForce(_golemObject.Rigidbody, CubeConfig.GOLEM_MIN_JUMP_HEIGHT) / _golemObject.Rigidbody.mass;
            float baseDuration = baseVelocity / Mathf.Abs(gravity) * CubeConfig.GolemJumpMoveTimeMultiplier;
            float velocityRatio = Mathf.Max(1f, _golemObject.Rigidbody.linearVelocity.y / baseVelocity);
            float duration = baseDuration * Mathf.Pow(velocityRatio, CubeConfig.GolemJumpMoveTimeExponent);
            return Mathf.Clamp(duration, CubeConfig.GolemMinMoveTime, CubeConfig.GolemMaxMoveTime);
        }

        private bool ReleaseJumpForce()
        {
            if (!_motionMotor.ReleaseJumpForce())
                return false;

            _groundSensor.NotifyAirborne();
            return true;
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
            _isChargeReleasing = false;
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