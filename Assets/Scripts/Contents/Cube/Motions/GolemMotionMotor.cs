using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Commar.CubicLand.Cube
{
    internal class GolemMotionMotor : IOnEnablable, IGolemGeometryProvider
    {
        /// <summary>회전 도중 자세/형상 조회 기준이 바뀌어도 원래 목표와 경계 궤적을 유지하기 위한 시작 기준.</summary>
        internal readonly struct BoundedRollTrajectory
        {
            /// <summary>궤적의 0도 기준 자세이며, 이어서 구르기를 시작하는 실제 자세와는 구분됨.</summary>
            public readonly Quaternion initialRotation;
            public readonly Quaternion targetRotation;
            public readonly Vector3 moveDirection;
            public readonly Vector3 rotationAxis;
            public readonly float trajectoryAngleOffset;
            public readonly float trajectoryHypotenuse;

            public BoundedRollTrajectory(Quaternion initialRotation, Quaternion targetRotation, Vector3 moveDirection,
                Vector3 rotationAxis, float trajectoryAngleOffset, float trajectoryHypotenuse)
            {
                this.initialRotation = initialRotation;
                this.targetRotation = targetRotation;
                this.moveDirection = moveDirection;
                this.rotationAxis = rotationAxis;
                this.trajectoryAngleOffset = trajectoryAngleOffset;
                this.trajectoryHypotenuse = trajectoryHypotenuse;
            }
        }

        private readonly IGolemObject _golemObject;
        private GolemMoveDirection _moveDirection;

        private float _chargedHeight = 0f;

        private readonly Vector3[] _objectDirections = new Vector3[6];

        private readonly List<Vector3Int> _tempList = new List<Vector3Int>();
        private readonly Dictionary<Direction3D, Vector3Int> _tempDictionary = new Dictionary<Direction3D, Vector3Int>();
        private readonly List<GolemCubeData> _edgeCubes = new List<GolemCubeData>();

        private static readonly Direction3D[] PRIORITY_CANDIDATES = new Direction3D[]
        {
            Direction3D.Front,
            Direction3D.Right,
            Direction3D.Back,
            Direction3D.Left
        };
        private static readonly Direction3D[] REVERSE_PRIORITY_CANDIDATES = new Direction3D[]
        {
            Direction3D.Back,
            Direction3D.Left,
            Direction3D.Right,
            Direction3D.Front
        };

        public CubeObject RotateAxisCube { get; private set; }
        public CubeObject UpEdgeCube { get; private set; }
        public CubeObject BackEdgeCube { get; private set; }
        public CubeObject FrontEdgeCube { get; private set; }

        public int GolemWidth { get; private set; }
        public int GolemHeight { get; private set; }
        public int GolemBack { get; private set; }

        public Quaternion ViewRotation { get; private set; }
        public bool HasJumpCharge => _chargedHeight > 0f;
        public bool NeedsScaleRestore => Transform.localScale != Vector3.one;

        private Transform Transform => _golemObject.Rigidbody.transform;

        internal GolemMotionMotor(IGolemObject golemObject)
        {
            _golemObject = golemObject;
        }

        public void OnEnable()
        {
            _chargedHeight = 0;

            _moveDirection = new GolemMoveDirection(Transform.forward, Transform.right, Transform.up);
            UpdateGeometryData();
        }

        public void FindEdgeCubeDatas(Direction3D direction, IList<GolemCubeData> cubeDatas)
        {
            _golemObject.StructureData.FindEdgeCubes(ConvertObjectDirection(direction), cubeDatas);
        }

        public void FindVisibleCubeDatas(Direction3D direction, IList<GolemCubeData> cubes)
        {
            _golemObject.StructureData.FindVisibleCubes(ConvertObjectDirection(direction), cubes);
        }

        public bool ReleaseJumpForce()
        {
            if (_chargedHeight > 0f && !_golemObject.Rigidbody.IsUnderGravity())
            {
                _golemObject.Rigidbody.AddForce(Vector3.up * CubeUtil.CalculateLiftForce(_golemObject.Rigidbody, _chargedHeight), ForceMode.Impulse);
                _chargedHeight = 0f;
                return true;
            }

            _chargedHeight = 0f;
            return false;
        }

        /// <summary>
        /// 현재 하단과 구른 뒤 하단까지의 길이를 직각삼각형의 두 변으로 삼아 경계 모서리 기준의 90도 구르기를 수행함.
        /// 수평 이동은 시작 각도 이후의 경계 궤적을 사용하고, 격자 종료점까지의 오차를 동작 중 부드럽게 반영함.
        /// 수직 이동은 실제 최하단의 접촉 높이에 경계 원호와 현의 높이 차를 더하여 침하 없이 반동 후 내려앉게 함.
        /// 큰 형상도 가볍게 튀도록 반동은 큐브 한 변의 1/4 이내로 제한하며, 시작과 끝에서는 0이 됨.
        /// 속도 콜백은 초당 90도 회전 횟수를 반환해야 하며, 구간 콜백에는 실제 회전을 마친 물리 시간(초)을 전달함.
        /// 첫 반복부터 진행률을 증가시켜 회전하고, 목표 각도를 적용한 마지막 물리 구간까지 통지함.
        /// 이어받은 궤적이 있으면 실제 현재 자세의 진행각을 기준으로 잔여 궤적 차분만 현재 위치에 더함.
        /// </summary>
        public IEnumerator MoveWithBoundedRoll(Direction direction, Func<float> rotationSpeedCallback,
            Action<float> rotationStepCallback, BoundedRollTrajectory? continuedTrajectory = null)
        {
            Quaternion startRotation = _golemObject.Rigidbody.rotation;
            BoundedRollTrajectory trajectory = continuedTrajectory ?? CreateBoundedRollTrajectory(direction,
                Quaternion.FromToRotation(_moveDirection.GetDirection(direction).normalized, _moveDirection.Down) * startRotation);
            float startAngle = continuedTrajectory.HasValue ? GetBoundedRollAngle(trajectory, startRotation) : 0f;
            float remainingAngle = 90f - startAngle;
            if (Quaternion.Angle(startRotation, trajectory.targetRotation) <= 0.01f)
                remainingAngle = 0f;
            float angleRatio = remainingAngle / 90f;
            float ratio = remainingAngle > 0.01f ? 0f : 1f;
            Vector3 startPosition = _golemObject.Rigidbody.position;
            Quaternion targetRotation = CubeUtil.GetNormalizedRotation(trajectory.targetRotation);
            float groundHeight = startPosition.y + GetGroundedRollSupport(startRotation, trajectory.moveDirection).y;
            float startHeight = Utils.GetHeightLineHyA(trajectory.trajectoryHypotenuse, startAngle + trajectory.trajectoryAngleOffset);
            float endHeight = Utils.GetHeightLineHyA(trajectory.trajectoryHypotenuse, 90f + trajectory.trajectoryAngleOffset);
            float startBase = Utils.GetBaseLineHyA(trajectory.trajectoryHypotenuse, startAngle + trajectory.trajectoryAngleOffset);
            Vector3 endPosition = startPosition - trajectory.moveDirection
                * (Utils.GetBaseLineHyA(trajectory.trajectoryHypotenuse, 90f + trajectory.trajectoryAngleOffset) - startBase);
            Vector3 targetPosition = CubeUtil.GetNormalizedPosition(endPosition);
            Vector3 correction = targetPosition - endPosition;
            targetPosition.y = groundHeight - GetGroundedRollSupport(targetRotation, trajectory.moveDirection).y;
            bool once = startAngle <= 50f;

            while (ratio < 1f)
            {
                float stepDeltaTime = Time.fixedDeltaTime;
                float speed = rotationSpeedCallback.Invoke();
                ratio = Mathf.Min(1f, ratio + speed * stepDeltaTime / angleRatio);

                Quaternion rotation = Quaternion.Slerp(startRotation, targetRotation, ratio);
                float angle = continuedTrajectory.HasValue ? startAngle + remainingAngle * ratio : Quaternion.Angle(startRotation, rotation);

                Vector3 position = startPosition - trajectory.moveDirection
                    * (Utils.GetBaseLineHyA(trajectory.trajectoryHypotenuse, angle + trajectory.trajectoryAngleOffset) - startBase);
                position += correction * Mathf.SmoothStep(0f, 1f, ratio);
                float bounce = Mathf.Max(0f, Utils.GetHeightLineHyA(trajectory.trajectoryHypotenuse, angle + trajectory.trajectoryAngleOffset)
                    - Mathf.Lerp(startHeight, endHeight, ratio));
                bounce = Mathf.Min(bounce, CubeConfig.CUBE_BASE_LENGTH * 0.25f * Mathf.Sin(Mathf.PI * ratio));
                position.y = groundHeight - GetGroundedRollSupport(rotation, trajectory.moveDirection).y + bounce;
                if (ratio >= 1f)
                    position = targetPosition;

                _golemObject.Rigidbody.MovePosition(position);
                _golemObject.Rigidbody.MoveRotation(rotation);

                if (angle > 50f && once)
                {
                    once = false;
                    UpdateGeometryData();
                }

                yield return YieldCache.WaitForFixedUpdate;
                rotationStepCallback?.Invoke(stepDeltaTime);
            }

            _golemObject.Rigidbody.ClearVelocity();
            _golemObject.Rigidbody.position = remainingAngle > 0.01f
                ? targetPosition : CubeUtil.GetNormalizedPosition(startPosition);
            _golemObject.Rigidbody.rotation = targetRotation;
            UpdateGeometryData();
        }

        /// <summary>
        /// 착지한 수평면을 전제로, 가장 낮은 전방 모서리를 지지점으로 삼아 구르는 방향의 다음 정규 각도까지 회전함.
        /// 자세별 지지점을 다시 구해 회전축을 바꾸고, 하단 높이를 시작 지면에 맞춰 형상 변화에 따른 들뜸/침하를 보정함.
        /// 지지점 궤적을 미리 계산하여 종료 격자를 고정하고, 필요한 수평 보정을 회전 중 분산하여 종료 후 밀림을 방지함.
        /// 속도 콜백은 제한된 초당 90도 회전 횟수를 반환해야 하며, 남은 각도 비율로 진행률을 환산함.
        /// 첫 반복부터 진행률을 증가시켜 회전하고, 목표 자세를 적용한 마지막 물리 구간(초)까지 통지함.
        /// targetPose가 있으면 다음 정규 각도를 새로 선택하지 않고 현재 자세부터 지정 목표까지의 잔여 각도만 진행함.
        /// </summary>
        public IEnumerator MoveWithGroundedRoll(Direction direction, Func<float> rotationSpeedCallback,
            Action<float> rotationStepCallback, Quaternion? targetPose = null)
        {
            Rigidbody rigidbody = _golemObject.Rigidbody;
            Vector3 moveDirection = _moveDirection.GetDirection(direction).normalized;
            Vector3 axis = Vector3.Cross(Vector3.up, moveDirection).normalized;

            Quaternion startRotation = rigidbody.rotation;
            float remainingAngle;
            Quaternion targetRotation;
            if (targetPose.HasValue)
            {
                targetRotation = targetPose.Value;
                remainingAngle = Quaternion.Angle(startRotation, targetRotation);
            }
            else
            {
                Quaternion normalizedRotation = CubeUtil.GetNormalizedRotation(startRotation);
                Quaternion difference = normalizedRotation * Quaternion.Inverse(startRotation);
                difference.ToAngleAxis(out remainingAngle, out Vector3 differenceAxis);
                if (remainingAngle > 180f)
                    remainingAngle -= 360f;
                if (Vector3.Dot(differenceAxis, axis) < 0f)
                    remainingAngle = -remainingAngle;
                if (remainingAngle <= 0.001f)
                    remainingAngle += 90f;

                targetRotation = CubeUtil.GetNormalizedRotation(Quaternion.AngleAxis(remainingAngle, axis) * startRotation);
            }
            targetRotation = CubeUtil.GetNormalizedRotation(targetRotation);

            Vector3 startPosition = rigidbody.position;
            Vector3 support = GetGroundedRollSupport(startRotation, moveDirection);
            float groundHeight = rigidbody.position.y + support.y;
            float angleRatio = remainingAngle / 90f;
            float ratio = targetPose.HasValue && remainingAngle <= 0.001f ? 1f : 0f;

            Vector3[] path = CreateGroundedRollPath(startRotation, targetRotation, moveDirection, remainingAngle);
            Vector3 endPosition = startPosition + path[path.Length - 1];
            Vector3 targetPosition = CubeUtil.GetNormalizedPosition(endPosition);
            Vector3 correction = targetPosition - endPosition;
            targetPosition.y = groundHeight - GetGroundedRollSupport(targetRotation, moveDirection).y;

            while (ratio < 1f)
            {
                float stepDeltaTime = Time.fixedDeltaTime;
                float speed = rotationSpeedCallback.Invoke();
                ratio = Mathf.Min(1f, ratio + speed * stepDeltaTime / angleRatio);

                Quaternion rotation = Quaternion.Slerp(startRotation, targetRotation, ratio);
                float pathIndex = ratio * (path.Length - 1);
                int index = Mathf.Min(Mathf.FloorToInt(pathIndex), path.Length - 2);
                Vector3 position = startPosition + Vector3.Lerp(path[index], path[index + 1], pathIndex - index);
                position += correction * Mathf.SmoothStep(0f, 1f, ratio);

                Vector3 nextSupport = GetGroundedRollSupport(rotation, moveDirection);
                position.y = groundHeight - nextSupport.y;
                if (ratio >= 1f)
                    position = targetPosition;
                rigidbody.MovePosition(position);
                rigidbody.MoveRotation(rotation);

                yield return YieldCache.WaitForFixedUpdate;
                rotationStepCallback?.Invoke(stepDeltaTime);
            }

            rigidbody.ClearVelocity();
            rigidbody.position = targetPosition;
            rigidbody.rotation = targetRotation;
            UpdateGeometryData();
        }

        /// <summary>
        /// 수평 지면에서 지지 모서리 주위로 구르는 위치 차분을 1도 이하 간격으로 적분하여 상대 궤적을 만듦.
        /// 물리 시간이나 가속에 무관한 동일 궤적으로 종료점을 예측하고 실제 이동에도 사용하므로 보정 기준이 흔들리지 않음.
        /// Rigidbody를 움직이지 않으며, 형상과 스케일이 동작 중 유지되는 것을 전제로 함. Y는 실제 자세별 지지 높이로 별도 계산함.
        /// </summary>
        private Vector3[] CreateGroundedRollPath(Quaternion startRotation, Quaternion targetRotation,
            Vector3 moveDirection, float angle)
        {
            int steps = Mathf.Max(1, Mathf.CeilToInt(angle));
            Vector3[] path = new Vector3[steps + 1];
            Quaternion previousRotation = startRotation;
            for (int i = 1; i <= steps; i++)
            {
                Quaternion rotation = Quaternion.Slerp(startRotation, targetRotation, (float)i / steps);
                Vector3 support = GetGroundedRollSupport(previousRotation, moveDirection);
                Quaternion delta = rotation * Quaternion.Inverse(previousRotation);
                Vector3 offset = support - delta * support;
                offset.y = 0f;
                path[i] = path[i - 1] + offset;
                previousRotation = rotation;
            }

            return path;
        }

        /// <summary>
        /// Core를 중심으로 구르는 방향과 위쪽의 외적을 회전축으로 사용하여 90도 회전함. 위치 보정이나 선속도 변경은 하지 않음.
        /// 속도 콜백에는 축에 수직인 평면의 최대 반경을 전달하며 형상/스케일이 유지되는 동안 시작 반경을 사용함.
        /// 접지되면 물리적으로 적용된 자세를 보존하고 원래 시작 기준과 목표를 통지하여 종료함.
        /// 최종 명령 뒤에도 접지를 먼저 확인하여 목표 도달과 착지가 겹치면 지상 종료 처리를 한 번만 수행할 수 있게 함.
        /// </summary>
        public IEnumerator Tumble(Direction direction, Func<float, float> rotationSpeedCallback, Action<float> rotationStepCallback,
            Func<bool> isGrounded, Action<BoundedRollTrajectory> landedCallback)
        {
            Rigidbody rigidbody = _golemObject.Rigidbody;
            Vector3 moveDirection = _moveDirection.GetDirection(direction).normalized;
            Vector3 axis = Vector3.Cross(Vector3.up, moveDirection).normalized;
            Quaternion startRotation = rigidbody.rotation;
            Quaternion targetRotation = Quaternion.AngleAxis(90f, axis) * startRotation;
            BoundedRollTrajectory trajectory = CreateBoundedRollTrajectory(direction, targetRotation);
            float radius = GetRotationRadius(Vector3.zero, startRotation, axis);
            float ratio = 0f;

            while (true)
            {
                if (isGrounded.Invoke())
                {
                    landedCallback.Invoke(trajectory);
                    yield break;
                }

                if (ratio >= 1f || Quaternion.Angle(rigidbody.rotation, targetRotation) <= 0.01f)
                    break;

                float stepDeltaTime = Time.fixedDeltaTime;
                float speed = rotationSpeedCallback.Invoke(radius);
                ratio = Mathf.Min(1f, ratio + speed * stepDeltaTime);
                rigidbody.MoveRotation(Quaternion.Slerp(startRotation, targetRotation, ratio));

                yield return YieldCache.WaitForFixedUpdate;
                rotationStepCallback?.Invoke(stepDeltaTime);
            }

            rigidbody.rotation = CubeUtil.GetNormalizedRotation(targetRotation);
            rigidbody.angularVelocity = Vector3.zero;
            UpdateGeometryData();
        }

        public IEnumerator Move(Direction direction, float duration)
        {
            Rigidbody rigidbody = _golemObject.Rigidbody;
            Vector3 moveDirection = _moveDirection.GetDirection(direction).normalized;
            Vector3 startPosition = rigidbody.position;
            Vector3 targetPosition = startPosition + moveDirection * CubeConfig.CUBE_BASE_LENGTH;
            FixedStepTimer timer = new FixedStepTimer(duration);

            while (!timer.IsCompleted)
            {
                Vector3 position = Vector3.Lerp(startPosition, targetPosition, timer.Progress);
                Vector3 velocity = (position - rigidbody.position) / Time.fixedDeltaTime;
                velocity.y = rigidbody.linearVelocity.y;
                rigidbody.linearVelocity = velocity;

                yield return timer.Advance();
            }

            Vector3 finalPosition = CubeUtil.GetNormalizedPosition(targetPosition);
            finalPosition.y = rigidbody.position.y;
            rigidbody.position = finalPosition;

            Vector3 finalVelocity = rigidbody.linearVelocity;
            finalVelocity.x = 0f;
            finalVelocity.z = 0f;
            rigidbody.linearVelocity = finalVelocity;
        }

        /// <summary>
        /// 하단 후보에서 선택한 큐브 중심을 수평 회전축 위치로 삼아 방향을 전환함.
        /// 회전에 따라 움직인 축 위치의 XZ 차이만 보정하여 축의 수평 위치를 유지하고 수직 이동은 보존함.
        /// 속도 콜백은 최대 수평 회전 반경을 받아 초당 90도 회전 횟수를 반환하며, 구간 콜백은 실제 회전을 마친 시간(초)을 받음.
        /// 첫 반복부터 진행률을 증가시켜 회전하고, 마지막 물리 구간의 통지를 마친 뒤 자세를 보정함.
        /// </summary>
        public IEnumerator Rotate(Direction direction, Func<float, float> rotationSpeedCallback, Action<float> rotationStepCallback)
        {
            Vector3Int rotateAxisPosition = FindRotateAxis(direction);
            RotateAxisCube = _golemObject.FindCube(rotateAxisPosition);

            Rigidbody rigidbody = _golemObject.Rigidbody;
            Quaternion startRotation = rigidbody.rotation;

            Vector3 moveDirection = _moveDirection.GetDirection(direction);
            Vector3 axisLocalPosition = (Vector3)(rotateAxisPosition - CubeConfig.CORE_POSITION) * CubeConfig.CUBE_BASE_LENGTH;
            float radius = GetRotationRadius(axisLocalPosition, startRotation, Vector3.up);
            Vector3 axisPosition = rigidbody.position + startRotation * axisLocalPosition;
            axisPosition.y = 0f;
            Quaternion moveRotation = Quaternion.FromToRotation(_moveDirection.Front, moveDirection);
            Quaternion targetRotation = moveRotation * startRotation;

            Quaternion startViewRotation = ViewRotation;
            Quaternion targetViewRotation = moveRotation * startViewRotation;

            float ratio = 0f;
            bool once = true;

            while (ratio < 1f)
            {
                float stepDeltaTime = Time.fixedDeltaTime;
                float speed = rotationSpeedCallback.Invoke(radius);
                ratio = Mathf.Min(1f, ratio + speed * stepDeltaTime);

                Quaternion rotation = Quaternion.Slerp(startRotation, targetRotation, ratio);

                rigidbody.MoveRotation(rotation);
                ViewRotation = Quaternion.Slerp(startViewRotation, targetViewRotation, ratio);

                if (ratio > 0.55f && once)
                {
                    once = false;
                    _moveDirection.Rotate(moveRotation);
                }

                Vector3 rotatedAxisPosition = rigidbody.position + rotation * axisLocalPosition;
                rotatedAxisPosition.y = 0f;
                Vector3 positionOffset = axisPosition - rotatedAxisPosition;
                positionOffset.y = 0f;
                rigidbody.position += positionOffset;

                yield return YieldCache.WaitForFixedUpdate;
                rotationStepCallback?.Invoke(stepDeltaTime);
            }

            if (once)
                _moveDirection.Rotate(moveRotation);

            Quaternion normalizedRotation = CubeUtil.GetNormalizedRotation(targetRotation);
            Vector3 rotatedFinalAxisPosition = rigidbody.position + normalizedRotation * axisLocalPosition;
            rotatedFinalAxisPosition.y = 0f;
            Vector3 finalPositionOffset = axisPosition - rotatedFinalAxisPosition;
            finalPositionOffset.y = 0f;

            rigidbody.rotation = normalizedRotation;
            rigidbody.position = CubeUtil.GetNormalizedPosition(rigidbody.position + finalPositionOffset);
            rigidbody.ClearVelocityKeepVertical();

            ViewRotation = _moveDirection.GetRotation();
        }

        /// <summary>
        /// 차지 진행률에 따라 높이와 스케일을 갱신함. 도중에 발사해도 높이 상한을 지키도록
        /// 차지 시간과 스케일은 그대로 두고 매 스텝 저장하는 점프 높이만 제한함.
        /// </summary>
        public IEnumerator ChargeJump(float timeRatio, Func<float, float, float> chargeOffsetCallback, float? maxJumpHeight = null)
        {
            if (_chargedHeight > 0f || chargeOffsetCallback == null)
                yield break;

            Utils.GetClosestAxisVector(Transform.GetDirections(), Vector3.up, out int index);
            index /= 2;
            Vector3 scaleDirection = new Vector3[] { Vector3.right, Vector3.up, Vector3.forward }[index];

            float bottomDistance = (GetGolemLength(Direction3D.Down) + 0.5f) * CubeConfig.CUBE_BASE_LENGTH;
            float maxHeight = CubeConfig.GOLEM_MIN_JUMP_HEIGHT + (GolemHeight - 1) * CubeConfig.GOLEM_JUMP_HEIGHT_PER_EXTRA_CUBE;
            Vector3 previousScale = Transform.localScale;

            float duration = GolemHeight * CubeConfig.GolemJumpChargeTime * timeRatio;
            FixedStepTimer timer = new FixedStepTimer(duration);

            while (!timer.IsCompleted)
            {
                float ratio = timer.Progress;
                float chargedHeight = maxHeight * ratio;

                Transform.localScale = Vector3.one - scaleDirection * ratio / 2f;
                float scale = Transform.localScale[index];
                float offset = (scale - previousScale[index]) * bottomDistance;
                Transform.position += chargeOffsetCallback.Invoke(offset, previousScale[index] / scale) * Vector3.up;
                _chargedHeight = Mathf.Max(chargedHeight, CubeConfig.GOLEM_MIN_JUMP_HEIGHT);

                if (maxJumpHeight.HasValue)
                {
                    if (chargedHeight >= maxJumpHeight.Value)
                    {
                        _chargedHeight = maxJumpHeight.Value;
                        break;
                    }
                }

                previousScale = Transform.localScale;

                yield return timer.Advance();
            }
        }

        public IEnumerator RestoreScale()
        {
            if (!NeedsScaleRestore)
                yield break;

            Vector3 startScale = Transform.localScale;
            Utils.GetClosestAxisVector(Transform.GetDirections(), Vector3.up, out int index);
            index /= 2;
            float bottomDistance = (GetGolemLength(Direction3D.Down) + 0.5f) * CubeConfig.CUBE_BASE_LENGTH;

            float scaleRate = (1f - startScale[index]) / 0.5f;
            float duration = CubeConfig.GolemSizeUpTime * scaleRate;
            FixedStepTimer timer = new FixedStepTimer(duration);
            float previousAxisScale = startScale[index];

            while (!timer.IsCompleted)
            {
                float ratio = timer.Progress;
                Vector3 scale = Vector3.Lerp(startScale, Vector3.one, ratio);

                Transform.position += (scale[index] - previousAxisScale) * bottomDistance * Vector3.up;
                Transform.localScale = scale;
                previousAxisScale = scale[index];

                yield return timer.Advance();
            }

            _golemObject.Rigidbody.position += (1f - previousAxisScale) * bottomDistance * Vector3.up;
            Transform.localScale = Vector3.one;
        }

        /// <summary>
        /// 지정한 시간(초) 동안 XZ 이동과 회전에 같은 진행률을 적용해 같은 물리 스텝에 목표 자세에 도달함.
        /// 접지 상태에서 기울기가 바뀔 때만 시작 자세의 최하단 높이를 유지하고, 그 외에는 수직 이동을 물리에 맡김.
        /// </summary>
        public IEnumerator MoveToPose(Vector3 targetPosition, Quaternion targetRotation, bool isGrounded, float duration)
        {
            Rigidbody rigidbody = _golemObject.Rigidbody;
            Vector3 startPosition = rigidbody.position;
            Quaternion startRotation = rigidbody.rotation;
            targetPosition.y = startPosition.y;

            bool shouldMove = startPosition != targetPosition;
            bool shouldRotate = Quaternion.Angle(startRotation, targetRotation) > 0f;
            if (!shouldMove && !shouldRotate)
                yield break;

            Quaternion delta = targetRotation * Quaternion.Inverse(startRotation);
            bool adjustHeight = isGrounded && shouldRotate && delta * Vector3.up != Vector3.up;
            float groundHeight = adjustHeight ? startPosition.y + GetGroundedRollSupport(startRotation, Vector3.zero).y : 0f;
            float time = 0f;

            while (time < duration)
            {
                time = Mathf.Min(time + Time.fixedDeltaTime, duration);
                float ratio = time / duration;
                Quaternion rotation = shouldRotate && time < duration ? Quaternion.Lerp(startRotation, targetRotation, ratio) : targetRotation;

                if (shouldMove || adjustHeight)
                {
                    Vector3 position = time >= duration ? targetPosition : Vector3.Lerp(startPosition, targetPosition, ratio);
                    position.y = adjustHeight ? groundHeight - GetGroundedRollSupport(rotation, Vector3.zero).y : rigidbody.position.y;
                    rigidbody.MovePosition(position);
                }

                if (shouldRotate)
                    rigidbody.MoveRotation(rotation);

                yield return YieldCache.WaitForFixedUpdate;
            }

            if (shouldRotate)
                UpdateGeometryData();
        }

        private void UpdateGeometryData()
        {
            RotateAxisCube = _golemObject.FindCube(FindRotateAxis(Direction.Right));
            UpEdgeCube = _golemObject.FindCube(FindAxisCandidates(Direction3D.Up)[0]);
            BackEdgeCube = _golemObject.FindCube(FindAxisCandidates(Direction3D.Back)[0]);
            FrontEdgeCube = _golemObject.FindCube(FindAxisCandidates(Direction3D.Front)[0]);

            GolemWidth = GetGolemLength(Direction3D.Left) + GetGolemLength(Direction3D.Right) + 1;
            GolemHeight = GetGolemLength(Direction3D.Down) + GetGolemLength(Direction3D.Up) + 1;
            GolemBack = GetGolemLength(Direction3D.Back) + 1;

            ViewRotation = _moveDirection.GetRotation();
        }

        private Vector3[] GetObjectDirections()
        {
            int index = 0;
            _objectDirections[index++] = Transform.right;
            _objectDirections[index++] = -Transform.right;
            _objectDirections[index++] = Transform.up;
            _objectDirections[index++] = -Transform.up;
            _objectDirections[index++] = Transform.forward;
            _objectDirections[index++] = -Transform.forward;

            return _objectDirections;
        }

        private Direction3D ConvertObjectDirection(Direction3D direction)
        {
            Vector3[] objectDirections = GetObjectDirections();
            Vector3 moveDirection = _moveDirection.GetDirection(direction);

            return DirectionUtils.ConvertDirection(objectDirections, moveDirection);
        }

        private int GetGolemLength(Direction3D direction)
        {
            return Mathf.Abs(_golemObject.StructureData.GetDirectionEdge(ConvertObjectDirection(direction)));
        }

        /// <summary>
        /// 지정 방향의 끝면에 있는 큐브 중 Core와의 격자 거리가 가장 가까운 좌표들을 축 후보로 반환함.
        /// 끝면에 있으면서 중심에 가까운 지점을 우선하고, 같은 거리의 후보는 이후 방향별 선택을 위해 함께 남김.
        /// 후보가 없으면 Core 좌표를 사용하며, 반환 목록은 다음 호출에서 재사용되므로 보관하지 않아야 함.
        /// </summary>
        private List<Vector3Int> FindAxisCandidates(Direction3D moveDirection)
        {
            _tempList.Clear();

            FindEdgeCubeDatas(moveDirection, _edgeCubes);
            if (_edgeCubes.Count <= 0)
            {
                _tempList.Add(CubeConfig.CORE_POSITION);
                return _tempList;
            }

            if (_edgeCubes.Count == 1)
            {
                _tempList.Add(_edgeCubes[0].shapePoisition);
                return _tempList;
            }

            float nearestDist = Vector3Int.Distance(CubeConfig.CORE_POSITION, _edgeCubes[0].shapePoisition);
            foreach (GolemCubeData cubeData in _edgeCubes)
            {
                float dist = Vector3Int.Distance(CubeConfig.CORE_POSITION, cubeData.shapePoisition);
                if (dist < nearestDist)
                {
                    _tempList.Clear();
                    _tempList.Add(cubeData.shapePoisition);
                    nearestDist = dist;
                }
                else if (dist == nearestDist)
                    _tempList.Add(cubeData.shapePoisition);
            }

            return _tempList;
        }

        /// <summary>
        /// 하단의 중심 근접 후보를 수평면에 투영하고 조작 기준 방향으로 분류하여 회전축의 격자 좌표를 선택함.
        /// 후보가 여럿이면 좌/우 회전에 정해진 방향 우선순위를 적용하고, 일치하는 방향이 없으면 Core 좌표를 사용함.
        /// </summary>
        private Vector3Int FindRotateAxis(Direction direction)
        {
            List<Vector3Int> nearestCubes = FindAxisCandidates(Direction3D.Down);

            if (nearestCubes.Count == 1)
                return nearestCubes[0];

            _tempDictionary.Clear();
            foreach (Vector3Int position in nearestCubes)
            {
                Vector3 dir = _golemObject.Rigidbody.rotation * (Vector3)(position - CubeConfig.CORE_POSITION);
                dir.y = 0f;

                Direction3D key = DirectionUtils.ConvertDirection(_moveDirection.GetDirections(), dir);
                _tempDictionary[key] = position;
            }

            Direction3D[] priorities = PRIORITY_CANDIDATES;
            if (direction == Direction.Left)
                priorities = REVERSE_PRIORITY_CANDIDATES;

            for (int i = 0; i < priorities.Length; i++)
            {
                if (_tempDictionary.TryGetValue(priorities[i], out Vector3Int position))
                    return position;
            }

            return CubeConfig.CORE_POSITION;
        }

        /// <summary>
        /// 지정된 로컬 축 위치에서 파괴되지 않은 큐브 형상까지의 최대 회전 반경(월드 거리)을 구함. rotationAxis는 월드 회전축임.
        /// 스케일/회전을 반영한 여덟 꼭짓점의 축 방향 성분을 제거하여 축에 수직인 평면에서 가장 먼 외곽을 찾음.
        /// 수직축이면 기존 XZ 반경과 같으며, 형상/스케일이 같으면 해당 축 주위의 회전 중 반경은 일정함.
        /// </summary>
        private float GetRotationRadius(Vector3 axisLocalPosition, Quaternion rotation, Vector3 rotationAxis)
        {
            float maxSqrRadius = 0f;
            float halfLine = CubeConfig.CUBE_BASE_LENGTH * 0.5f;
            Vector3 scale = Transform.lossyScale;
            rotationAxis.Normalize();

            foreach (GolemCubeData cube in _golemObject.StructureData.CubeDatas.Values)
            {
                if (cube.IsBreaked)
                    continue;

                Vector3 center = (Vector3)(cube.shapePoisition - CubeConfig.CORE_POSITION) * CubeConfig.CUBE_BASE_LENGTH;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = new Vector3((i & 1) == 0 ? -halfLine : halfLine,
                        (i & 2) == 0 ? -halfLine : halfLine, (i & 4) == 0 ? -halfLine : halfLine);
                    Vector3 offset = rotation * (Vector3.Scale(center + corner, scale) - axisLocalPosition);
                    Vector3 projected = offset - rotationAxis * Vector3.Dot(offset, rotationAxis);
                    maxSqrRadius = Mathf.Max(maxSqrRadius, projected.sqrMagnitude);
                }
            }

            return Mathf.Sqrt(maxSqrRadius);
        }

        /// <summary>
        /// 주어진 자세에서 수평 지면을 지지하는 모서리의 Core 기준 월드 오프셋을 구함. moveDirection은 구르는 월드 방향임.
        /// 아래 방향을 로컬 축으로 변환해 가려지지 않은 큐브를 추리고, 각 큐브의 하단 모서리를 비교함.
        /// 최저 높이가 같으면 진행 방향의 가장 앞쪽을 선택해 구르기 시작 지점을 정하며, 회전축 방향 성분은 모서리 중앙을 사용함.
        /// </summary>
        private Vector3 GetGroundedRollSupport(Quaternion rotation, Vector3 moveDirection)
        {
            Vector3 localDown = Quaternion.Inverse(rotation) * Vector3.down;
            Vector3 localForward = Quaternion.Inverse(rotation) * moveDirection;
            Direction3D downDirection = DirectionUtils.ConvertDirection(localDown);

            _golemObject.StructureData.FindVisibleCubes(downDirection, _edgeCubes);

            Vector3 corner = Vector3.zero;
            for (int i = 0; i < 3; i++)
            {
                float component = Mathf.Abs(localDown[i]) > 0.0001f ? localDown[i] : localForward[i];
                if (Mathf.Abs(component) > 0.0001f)
                    corner[i] = Mathf.Sign(component) * CubeConfig.CUBE_BASE_LENGTH * 0.5f;
            }

            Vector3 support = Vector3.zero;
            float lowest = float.PositiveInfinity;
            float front = float.NegativeInfinity;
            Vector3 scale = Transform.lossyScale;

            foreach (GolemCubeData cube in _edgeCubes)
            {
                Vector3 localPosition = (Vector3)(cube.shapePoisition - CubeConfig.CORE_POSITION) * CubeConfig.CUBE_BASE_LENGTH;
                Vector3 point = rotation * Vector3.Scale(localPosition + corner, scale);
                float distance = Vector3.Dot(point, moveDirection);

                if (point.y < lowest - 0.0001f || (Mathf.Abs(point.y - lowest) <= 0.0001f && distance > front))
                {
                    support = point;
                    lowest = point.y;
                    front = distance;
                }
            }

            return support;
        }

        /// <summary>
        /// 현재 자세에서 두 하단 길이로 경계 궤적을 고정함. 회전이 시작되기 전에 계산하여 중간 자세의 축 변환이 섞이지 않게 함.
        /// 위치는 저장하지 않으며, 재개 시점의 실제 위치를 차분 이동의 출발점으로 사용함.
        /// </summary>
        private BoundedRollTrajectory CreateBoundedRollTrajectory(Direction direction, Quaternion targetRotation)
        {
            Vector3 moveDirection = _moveDirection.GetDirection(direction).normalized;
            float halfLine = CubeConfig.CUBE_BASE_LENGTH / 2f;
            float currentHeight = (GetGolemLength(Direction3D.Down) * 2f + 1f) * halfLine;
            float nextHeight = (GetGolemLength(DirectionUtils.ConvertDirection2DTo3D(direction)) * 2f + 1f) * halfLine;

            return new BoundedRollTrajectory(_golemObject.Rigidbody.rotation, targetRotation, moveDirection,
                Vector3.Cross(Vector3.up, moveDirection).normalized,
                Utils.GetAngleBH(nextHeight, currentHeight), Utils.GetHypotenuseBH(nextHeight, currentHeight));
        }

        /// <summary>
        /// 원래 시작 자세에 대한 실제 자세의 회전에서 지정 축의 twist 성분을 추출하여 진행각(도)을 구함.
        /// 명령 진행률을 사용하지 않으므로 물리 적용이 지연되거나 충돌로 자세가 달라져도 이미 돈 구간을 다시 이동하지 않음.
        /// </summary>
        private float GetBoundedRollAngle(BoundedRollTrajectory trajectory, Quaternion rotation)
        {
            Quaternion delta = rotation * Quaternion.Inverse(trajectory.initialRotation);
            float axisComponent = Vector3.Dot(new Vector3(delta.x, delta.y, delta.z), trajectory.rotationAxis);
            float angle = 2f * Mathf.Atan2(axisComponent, delta.w) * Mathf.Rad2Deg;

            return Mathf.Clamp(Mathf.DeltaAngle(0f, angle), 0f, 90f);
        }
    }
}