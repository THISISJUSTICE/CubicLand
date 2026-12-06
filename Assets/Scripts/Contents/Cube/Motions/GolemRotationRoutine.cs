using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Commar.CubicLand.Cube
{
    /// <summary>
    /// 회전별 물리 설정과 속도 계산, 회전 시간 통지를 묶어 실행 열거자를 제공함.
    /// 전달받은 가속 상태를 공유하며, 실행 중단 시 정상 완료의 End는 실행하지 않음.
    /// </summary>
    internal class GolemRotationRoutine
    {
        private readonly IGolemObject _golemObject;
        private readonly IGroundSensor _groundSensor;
        private readonly GolemMotionMotor _motionMotor;
        private readonly GolemRotationAcceleration _rotationAcceleration;

        private readonly List<GolemCubeData> _edgeCubes = new List<GolemCubeData>();

        private bool IsAirborne => !_groundSensor.IsGrounded;

        internal GolemRotationRoutine(IGolemObject golemObject, IGroundSensor groundSensor,
            GolemMotionMotor motionMotor, GolemRotationAcceleration rotationAcceleration)
        {
            _golemObject = golemObject;
            _groundSensor = groundSensor;
            _motionMotor = motionMotor;
            _rotationAcceleration = rotationAcceleration;
        }

        /// <summary>
        /// 중력을 끈 지상 Roll을 실행하고, 남은 하강 가속 추가분은 지상 속도 계산으로 감속함.
        /// 정상 종료에서만 연속 회전 종료 시각을 기록하며, 물리 시간은 완료된 회전 구간마다 누적함.
        /// </summary>
        public IEnumerator Roll(Direction direction)
        {
            _golemObject.Rigidbody.useGravity = false;
            SetMotionConstraints(false, false);
            _rotationAcceleration.Begin(GolemRotationType.Roll, direction, Time.fixedTimeAsDouble);
            float baseSpeed = 1f / CalculateMoveTime();

            _golemObject.SetAttackMode(true);
            yield return _motionMotor.MoveWithGroundedRoll(direction, GetRollSpeed, OnRotationStep);
            _rotationAcceleration.End(Time.fixedTimeAsDouble);

            float GetRollSpeed()
            {
                // 지상 회전은 새 하강 가속을 만들지 않고 이전 회전에서 남은 추가분만 감속함.
                return _rotationAcceleration.UpdateSpeed(baseSpeed, baseSpeed, false,
                    0f, 0f, Time.fixedDeltaTime);
            }
        }

        /// <summary>
        /// 공중 Roll과 착지 후 잔여 Roll을 하나의 회전으로 실행함.
        /// 착지 궤적이 반환된 경우에만 중력과 제약을 전환하며 공격 모드와 가속 상태는 중간에 끊지 않음.
        /// 접지 여부와 수직 속도는 각 콜백 실행 시 다시 읽음.
        /// </summary>
        public IEnumerator Tumble(Direction direction)
        {
            _rotationAcceleration.Begin(GolemRotationType.Roll, direction, Time.fixedTimeAsDouble);
            float baseSpeed = 1f / CalculateMoveTime();
            GolemMotionMotor.BoundedRollTrajectory? landingTrajectory = null;

            _golemObject.Rigidbody.useGravity = true;
            SetMotionConstraints(true, false);
            _golemObject.SetAttackMode(true);

            yield return _motionMotor.Tumble(direction, GetAirSpeed, OnRotationStep,
                () => !IsAirborne, trajectory => landingTrajectory = trajectory);

            if (landingTrajectory.HasValue)
            {
                _golemObject.Rigidbody.useGravity = false;
                SetMotionConstraints(false, false);
                yield return _motionMotor.MoveWithBoundedRoll(direction, GetGroundSpeed, OnRotationStep, landingTrajectory.Value);
            }

            _rotationAcceleration.End(Time.fixedTimeAsDouble);

            float GetAirSpeed(float radius)
            {
                return _rotationAcceleration.UpdateSpeed(baseSpeed, baseSpeed, IsAirborne,
                    _golemObject.Rigidbody.linearVelocity.y, radius, Time.fixedDeltaTime);
            }

            float GetGroundSpeed()
            {
                return _rotationAcceleration.UpdateSpeed(baseSpeed, baseSpeed, false, 0f, 0f, Time.fixedDeltaTime);
            }
        }

        /// <summary>
        /// 열거자를 반환하는 즉시 회전 가속을 시작하고, 물리 설정과 실제 회전은 열거 시 실행함.
        /// 시작 기록과 동작 상태 설정의 기존 순서를 보존하기 위한 것으로, 반환한 열거자는 즉시 실행해야 함.
        /// </summary>
        public IEnumerator Rotate(Direction direction)
        {
            _rotationAcceleration.Begin(GolemRotationType.Rotate, direction, Time.fixedTimeAsDouble);
            return RotateCoroutine(direction);
        }

        /// <summary>
        /// 하단 큐브 수의 마찰과 0.9배 동작 시간을 각각 제한하여 공중/지상 기본 속도를 구함.
        /// 중력 설정은 변경하지 않고, 접지 상태와 수직 속도를 매 콜백에서 읽어 가속 및 착지 감속에 반영함.
        /// </summary>
        private IEnumerator RotateCoroutine(Direction direction)
        {
            SetMotionConstraints(false, false);
            _motionMotor.FindEdgeCubeDatas(Direction3D.Down, _edgeCubes);

            int bottomCount = _edgeCubes.Count;
            float moveTime = ClampMoveTime(CalculateMoveTime() * 0.9f);
            float groundDuration = ClampMoveTime(Mathf.Max(moveTime, moveTime * (CubeConfig.GolemRotateFriction * (bottomCount - 1))));
            float baseSpeed = 1f / moveTime;
            float groundSpeed = 1f / groundDuration;

            _golemObject.SetAttackMode(true);
            yield return _motionMotor.Rotate(direction, GetRotationSpeed, OnRotationStep);

            _rotationAcceleration.End(Time.fixedTimeAsDouble);

            float ClampMoveTime(float moveTime) => Mathf.Clamp(moveTime, CubeConfig.GolemMinMoveTime, CubeConfig.GolemMaxMoveTime);

            float GetRotationSpeed(float radius)
            {
                return _rotationAcceleration.UpdateSpeed(baseSpeed, groundSpeed, IsAirborne,
                    _golemObject.Rigidbody.linearVelocity.y, radius, Time.fixedDeltaTime);
            }
        }

        private float CalculateMoveTime()
        {
            return _golemObject.CalculateMoveTime(CubeConfig.GolemInitMoveTime, CubeConfig.GolemMinMoveTime, CubeConfig.GolemMaxMoveTime);
        }

        // 실제 회전을 마친 구간의 시간(초)에 현재 물리 시각과 접지 상태를 함께 전달함.
        private void OnRotationStep(float deltaTime)
        {
            _rotationAcceleration.Advance(Time.fixedTimeAsDouble, deltaTime, IsAirborne);
        }

        private void SetMotionConstraints(bool isFreezePosition, bool isFreezeRotation)
        {
            _golemObject.Rigidbody.FreezePositionXZ(isFreezePosition);
            _golemObject.Rigidbody.FreezeRotation(isFreezeRotation);
        }
    }
}