using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Commar.CubicLand.Cube
{
    public class GolemMotionController : IGolemMotionController, ICubeMotionAdjuster, IOnEnablable
    {
        private const float MOVE_JUMP_HEIGHT = CubeConfig.CUBE_BASE_LENGTH * 0.5f;

        private readonly IGolemObject _golemObject;
        private readonly IGroundSensor _groundSensor;
        private readonly GolemMotionMotor _motionMotor;

        private readonly List<GolemCubeData> _edgeCubes = new List<GolemCubeData>();

        private Coroutine _coroutine;
        private bool _isChargeReleasing = false;
        private bool _hasMovedJumping;

        public GolemMoveState MoveState { get; private set; }
        public bool IsStun { get; private set; }
        public bool IsAirborne => !_groundSensor.IsGrounded;
        public IGolemGeometryProvider GeometryProvider => _motionMotor;

        public GolemMotionController(IGolemObject golemObject, IGroundSensor groundSensor)
        {
            _golemObject = golemObject;
            _motionMotor = new GolemMotionMotor(golemObject);
            _groundSensor = groundSensor;
            _groundSensor.OnGrounded += OnGrounded;

            golemObject.AddUnityRoutine(this);
        }

        public void OnEnable()
        {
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
                if (_golemObject.Rigidbody.linearVelocity.y > 0f)
                {
                    if (!_hasMovedJumping && MoveState != GolemMoveState.Moving)
                    {
                        _hasMovedJumping = true;
                        StartCoroutine(MoveInAirCoroutine(direction));
                        return true;
                    }
                }
                else
                {

                }
            }
            else
            {
                StartCoroutine(MoveCoroutine(direction));
                return true;
            }

            return false;
        }

        public bool Rotate(bool isRight)
        {
            if (IsStun || MoveState != GolemMoveState.Idle || _coroutine != null)
                return false;

            Direction direction = Direction.Right;
            if (!isRight)
                direction = Direction.Left;

            StartCoroutine(RotateCoroutine(direction));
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

        private IEnumerator MoveCoroutine(Direction direction)
        {
            MoveState = GolemMoveState.Moving;
            _golemObject.Rigidbody.useGravity = false;

            if (direction == Direction.Front)
            {
                SetMotionConstraints(false, true);

                float velocity = CubeUtil.CalculateLiftForce(_golemObject.Rigidbody, MOVE_JUMP_HEIGHT) / _golemObject.Rigidbody.mass;
                float duration = velocity / Mathf.Abs(Physics.gravity.y) * CubeConfig.GolemJumpMoveTimeMultiplier;

                yield return _motionMotor.MoveWithJump(direction, duration, MOVE_JUMP_HEIGHT);
            }
            else
            {
                SetMotionConstraints(false, false);

                _golemObject.SetAttackMode(true);
                yield return _motionMotor.MoveWithGroundedRoll(direction, CalculateMoveTime());
                _golemObject.SetAttackMode(false);
            }

            _golemObject.Rigidbody.useGravity = true;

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

        private IEnumerator TumbleCoroutine(Direction direction)
        {
            // TODO: 높이와 착지까지의 시간을 기준으로 Tumble 분기
            // yield return _motionMotor.Tumble(direction, duration);
            throw new System.NotImplementedException();
        }

        private IEnumerator RotateCoroutine(Direction direction)
        {
            MoveState = GolemMoveState.Moving;
            SetMotionConstraints(false, false);
            _motionMotor.FindEdgeCubeDatas(Direction3D.Down, _edgeCubes);

            int bottomCount = _edgeCubes.Count;
            float moveTime = ClampMoveTime(CalculateMoveTime() * 0.9f);
            float groundDuration = ClampMoveTime(Mathf.Max(moveTime, moveTime * (CubeConfig.GolemRotateFriction * (bottomCount - 1))));
            float baseSpeed = 1f / moveTime;
            float groundSpeed = 1f / groundDuration;
            float speed = IsAirborne ? GetAirSpeed() : groundSpeed;

            _golemObject.SetAttackMode(true);
            yield return _motionMotor.Rotate(direction, GetRotationSpeed);
            _golemObject.SetAttackMode(false);

            SetIdleState();
            CompleteCurrentCoroutine();

            float ClampMoveTime(float moveTime) => Mathf.Clamp(moveTime, CubeConfig.GolemMinMoveTime, CubeConfig.GolemMaxMoveTime);

            float GetAirSpeed()
            {
                float fallSpeed = Mathf.Max(0f, -_golemObject.Rigidbody.linearVelocity.y);
                float bonus = Mathf.Min(fallSpeed * CubeConfig.GolemAirRotateSpeedRate, CubeConfig.GolemAirRotateMaxSpeedBonus);
                return baseSpeed * (1f + bonus);
            }

            float GetRotationSpeed()
            {
                if (IsAirborne)
                    speed = GetAirSpeed();
                else
                    speed = Mathf.MoveTowards(speed, groundSpeed,
                        baseSpeed * Time.fixedDeltaTime / CubeConfig.GolemRotateLandingSlowdownTime);

                return speed;
            }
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

        private float CalculateMoveTime()
        {
            return _golemObject.CalculateMoveTime(CubeConfig.GolemInitMoveTime, CubeConfig.GolemMinMoveTime, CubeConfig.GolemMaxMoveTime);
        }

        private void OnGrounded()
        {
            _hasMovedJumping = false;
        }

        private void StopCurrentCoroutine()
        {
            if (_coroutine != null)
                _golemObject.StopCoroutine(_coroutine);

            _coroutine = null;
        }

        private void StartCoroutine(IEnumerator coroutine)
        {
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