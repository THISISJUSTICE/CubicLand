using UnityEngine;

namespace Commar.CubicLand.Cube
{
    internal enum GolemRotationType
    {
        Rotate,
        Roll
    }

    internal sealed class GolemRotationAcceleration
    {
        private GolemRotationType _lastType;
        private Direction _lastDirection;

        private double _lastEndTime;
        private double _lastStepTime = double.NegativeInfinity;

        private bool _hasRotation;
        private bool _isRotating;
        private float _fallSpeedBonus;

        public float ContinuousRotationTime { get; private set; }
        public float AirRotationTime { get; private set; }

        /// <summary>
        /// 회전을 시작하며 유형/방향과 종료 이후 물리 시간(초)으로 누적 시간의 유지 여부를 결정함.
        /// 같은 유형/방향이면 진행 중이거나 허용 간격 안에 재개할 때 유지하고, 그 외에는 두 누적 시간을 초기화함.
        /// 시작 자체는 시간을 누적하지 않으며, 연속성이 유지되면 남아 있는 하강 가속 추가 속도도 보존함.
        /// </summary>
        public void Begin(GolemRotationType type, Direction direction, double fixedTime)
        {
            if (!CanContinue(type, direction, fixedTime))
                Reset();

            _lastType = type;
            _lastDirection = direction;
            _hasRotation = true;
            _isRotating = true;
        }

        /// <summary>
        /// 상태를 변경하지 않고 동일 유형/방향의 회전이 이어질 수 있는지 판정함.
        /// 진행 중이거나 종료 물리 시각(초)부터 허용 간격 이내이면 유지하며, 초기화된 상태에서는 인정하지 않음.
        /// </summary>
        public bool CanContinue(GolemRotationType type, Direction direction, double fixedTime)
        {
            return _hasRotation && type == _lastType && direction == _lastDirection
                && (_isRotating || fixedTime - _lastEndTime <= CubeConfig.GolemContinuousRotateMaxInterval + 0.000001d);
        }

        /// <summary>
        /// 완료된 실제 회전 구간의 길이(초)를 누적함. fixedTime은 해당 구간 종료 시점의 물리 시각(초)임.
        /// 실제 회전이 있었던 구간만 전달해야 하며, 종료 상태나 이미 처리한 시각의 통지는 무시해 중복 누적을 막음.
        /// 접지 상태에서는 공중 시간만 초기화하여 연속 회전 시간과 독립적으로 관리함.
        /// </summary>
        public void Advance(double fixedTime, float deltaTime, bool isAirborne)
        {
            if (!_isRotating || fixedTime <= _lastStepTime || deltaTime <= 0f)
                return;

            _lastStepTime = fixedTime;
            ContinuousRotationTime += deltaTime;

            if (isAirborne)
                AirRotationTime += deltaTime;
            else
                ResetAirRotationTime();
        }

        /// <summary>
        /// 회전 누적을 중지하고 종료 물리 시각(초)을 기록함. 누적 시간은 보존하여 다음 시작의 연속성 판정에 사용함.
        /// 마지막 회전 구간의 누적을 마친 뒤 호출해야 하며, 종료 자체는 시간을 추가하지 않음.
        /// </summary>
        public void End(double fixedTime)
        {
            if (!_isRotating)
                return;

            _isRotating = false;
            _lastEndTime = fixedTime;
        }

        public void ResetAirRotationTime()
        {
            AirRotationTime = 0f;
        }

        /// <summary>
        /// 제한된 기본/지면 속도(초당 90도 회전 횟수)를 접지 상태에 따라 즉시 적용하고 하강 가속 추가 속도만 갱신함.
        /// 공중에서는 수직 속도와 최대 수평 반경으로 추가분을 계산하고, 지상에서는 deltaTime(초)만큼 추가분만 0으로 감속함.
        /// 하강 가속을 사용하지 않으면 추가분은 즉시 0으로 처리함. 기본 속도와 추가분을 합산한 뒤 연속 회전 배율과 최종 제한을 적용함.
        /// 이 함수는 회전 시간을 누적하지 않으며 지면 마찰과 연속 회전 배율은 착지 감속 대상이 아님.
        /// 물리 스텝마다 한 번 호출해야 하며, 같은 스텝에서 반복 호출하면 착지 감속이 중복 적용될 수 있음.
        /// </summary>
        public float UpdateSpeed(float baseSpeed, float groundSpeed, bool isAirborne,
            float verticalSpeed, float radius, float deltaTime, bool applyFallAcceleration = true)
        {
            if (!applyFallAcceleration)
                _fallSpeedBonus = 0f;
            else if (isAirborne)
                _fallSpeedBonus = baseSpeed * (GetFallMultiplier(verticalSpeed, radius) - 1f);
            else
                _fallSpeedBonus = Mathf.MoveTowards(_fallSpeedBonus, 0f,
                    baseSpeed * deltaTime / CubeConfig.GolemRotateLandingSlowdownTime);

            if (!isAirborne)
                ResetAirRotationTime();

            float currentBaseSpeed = isAirborne ? baseSpeed : groundSpeed;
            float speed = (currentBaseSpeed + _fallSpeedBonus) * GetContinuousMultiplier();
            return ClampSpeed(speed);
        }

        /// <summary>
        /// 누적 회전 시간에 비례하는 추가 배율에 상한을 적용함. 접지 여부와 무관하며 상태를 변경하지 않음.
        /// </summary>
        public float GetContinuousMultiplier()
        {
            float bonus = Mathf.Min(ContinuousRotationTime * CubeConfig.GolemContinuousRotateSpeedRate,
                CubeConfig.GolemContinuousRotateMaxSpeedBonus);
            return 1f + bonus;
        }

        /// <summary>
        /// 수직 속도(월드 거리/초, 위쪽이 양수)와 최대 수평 회전 반경(월드 거리)으로 하강 가속 배율을 구함.
        /// 반경이 클수록 하강 가속 추가분을 줄이고 공중 회전 시간 배율과 전용 상한을 적용함. 기본 속도에는 영향을 주지 않으며 상승/정지 중에는 1배를 반환함.
        /// </summary>
        public float GetFallMultiplier(float verticalSpeed, float radius)
        {
            float bonus = Mathf.Max(0f, -verticalSpeed) * CubeConfig.GolemAirRotateSpeedRate
                * (1f / (1f + radius * CubeConfig.GolemAirRotateRadiusDampingRate))
                * (1f + AirRotationTime * CubeConfig.GolemAirRotateTimeRate);
            return 1f + Mathf.Min(bonus, CubeConfig.GolemAirRotateMaxSpeedBonus);
        }

        public void Reset()
        {
            ContinuousRotationTime = 0f;
            AirRotationTime = 0f;
            _lastEndTime = 0d;
            _lastStepTime = double.NegativeInfinity;
            _hasRotation = false;
            _isRotating = false;
            _fallSpeedBonus = 0f;
        }

        private static float ClampSpeed(float speed)
        {
            return Mathf.Clamp(speed, 1f / CubeConfig.GolemMaxMoveTime, 1f / CubeConfig.GolemMinMoveTime);
        }
    }
}