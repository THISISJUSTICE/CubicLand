using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Commar.CubicLand.Cube
{
    internal class GolemMotionMotor : IOnEnablable, IGolemGeometryProvider
    {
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
        /// 대각선 길이와 회전각의 삼각함수로 Core 궤적을 구하고, 이전 각도와의 차이만 위치에 반영함.
        /// 속도 콜백은 초당 90도 회전 횟수를 반환해야 하며, 구간 콜백에는 실제 회전을 마친 물리 시간(초)을 전달함.
        /// 첫 반복부터 진행률을 증가시켜 회전하고, 목표 각도를 적용한 마지막 물리 구간까지 통지함.
        /// </summary>
        public IEnumerator MoveWithBoundedRoll(Direction direction, Func<float> rotationSpeedCallback, Action<float> rotationStepCallback)
        {
            Vector3 moveDirection = _moveDirection.GetDirection(direction).normalized;
            float halfLine = CubeConfig.CUBE_BASE_LENGTH / 2f;

            int currentDownLength = GetGolemLength(Direction3D.Down);
            int nextDownLength = GetGolemLength(DirectionUtils.ConvertDirection2DTo3D(direction));

            float currentHeight = (currentDownLength * 2f + 1f) * halfLine;
            float nextHeight = (nextDownLength * 2f + 1f) * halfLine;
            float rollAxisAngle = Utils.GetAngleBH(nextHeight, currentHeight);
            float rollHypot = Utils.GetHypotenuseBH(nextHeight, currentHeight);
            float previousAngle = 0f;

            Quaternion startRotation = _golemObject.Rigidbody.rotation;
            Quaternion targetRotation = Quaternion.FromToRotation(moveDirection, _moveDirection.Down) * startRotation;
            float ratio = 0f;

            bool once = true;

            while (ratio < 1f)
            {
                float stepDeltaTime = Time.fixedDeltaTime;
                float speed = rotationSpeedCallback.Invoke();
                ratio = Mathf.Min(1f, ratio + speed * stepDeltaTime);

                Quaternion rotation = Quaternion.Slerp(startRotation, targetRotation, ratio);
                float angle = Quaternion.Angle(startRotation, rotation);

                Vector3 position = _golemObject.Rigidbody.position;
                position += Vector3.up * (Utils.GetHeightLineHyA(rollHypot, angle + rollAxisAngle)
                    - Utils.GetHeightLineHyA(rollHypot, previousAngle + rollAxisAngle));
                position += -moveDirection * (Utils.GetBaseLineHyA(rollHypot, angle + rollAxisAngle)
                    - Utils.GetBaseLineHyA(rollHypot, previousAngle + rollAxisAngle));

                _golemObject.Rigidbody.MovePosition(position);
                _golemObject.Rigidbody.MoveRotation(rotation);

                previousAngle = angle;

                if (angle > 50f && once)
                {
                    once = false;
                    UpdateGeometryData();
                }

                yield return YieldCache.WaitForFixedUpdate;
                rotationStepCallback?.Invoke(stepDeltaTime);
            }

            _golemObject.Rigidbody.ClearVelocity();
            _golemObject.Rigidbody.position = CubeUtil.GetNormalizedPosition(_golemObject.Rigidbody.position);
            _golemObject.Rigidbody.rotation = CubeUtil.GetNormalizedRotation(_golemObject.Rigidbody.rotation);
            UpdateGeometryData();
        }

        /// <summary>
        /// 착지한 수평면을 전제로, 가장 낮은 전방 모서리를 지지점으로 삼아 구르는 방향의 다음 정규 각도까지 회전함.
        /// 자세별 지지점을 다시 구해 회전축을 바꾸고, 하단 높이를 시작 지면에 맞춰 형상 변화에 따른 들뜸/침하를 보정함.
        /// 속도 콜백은 제한된 초당 90도 회전 횟수를 반환해야 하며, 남은 각도 비율로 진행률을 환산함.
        /// 첫 반복부터 진행률을 증가시켜 회전하고, 목표 자세를 적용한 마지막 물리 구간(초)까지 통지함.
        /// </summary>
        public IEnumerator MoveWithGroundedRoll(Direction direction, Func<float> rotationSpeedCallback, Action<float> rotationStepCallback)
        {
            Rigidbody rigidbody = _golemObject.Rigidbody;
            Vector3 moveDirection = _moveDirection.GetDirection(direction).normalized;
            Vector3 axis = Vector3.Cross(Vector3.up, moveDirection).normalized;

            Quaternion startRotation = rigidbody.rotation;
            Quaternion normalizedRotation = CubeUtil.GetNormalizedRotation(startRotation);
            Quaternion difference = normalizedRotation * Quaternion.Inverse(startRotation);
            difference.ToAngleAxis(out float remainingAngle, out Vector3 differenceAxis);
            if (remainingAngle > 180f)
                remainingAngle -= 360f;
            if (Vector3.Dot(differenceAxis, axis) < 0f)
                remainingAngle = -remainingAngle;
            if (remainingAngle <= 0.001f)
                remainingAngle += 90f;

            Quaternion targetRotation = CubeUtil.GetNormalizedRotation(Quaternion.AngleAxis(remainingAngle, axis) * startRotation);
            Vector3 support = GetGroundedRollSupport(startRotation, moveDirection);
            float groundHeight = rigidbody.position.y + support.y;
            float angleRatio = remainingAngle / 90f;
            float ratio = 0f;
            Quaternion previousRotation = startRotation;

            while (ratio < 1f)
            {
                float stepDeltaTime = Time.fixedDeltaTime;
                float speed = rotationSpeedCallback.Invoke();
                ratio = Mathf.Min(1f, ratio + speed * stepDeltaTime / angleRatio);

                Quaternion rotation = Quaternion.Slerp(startRotation, targetRotation, ratio);
                support = GetGroundedRollSupport(previousRotation, moveDirection);
                Vector3 pivot = rigidbody.position + support;
                Quaternion deltaRotation = rotation * Quaternion.Inverse(previousRotation);
                Vector3 position = pivot + deltaRotation * (rigidbody.position - pivot);

                Vector3 nextSupport = GetGroundedRollSupport(rotation, moveDirection);
                position.y = groundHeight - nextSupport.y;
                rigidbody.MovePosition(position);
                rigidbody.MoveRotation(rotation);
                previousRotation = rotation;

                yield return YieldCache.WaitForFixedUpdate;
                rotationStepCallback?.Invoke(stepDeltaTime);
            }

            rigidbody.ClearVelocity();
            rigidbody.rotation = targetRotation;
            UpdateGeometryData();
        }

        public IEnumerator Tumble(Direction direction, float duration)
        {
            // TODO: 구현
            throw new System.NotImplementedException();
        }

        /// <summary>
        /// 바닥에 붙었을 때만 정상 동작함
        /// </summary>
        public IEnumerator MoveWithJump(Direction direction, float duration, float jumpHeight)
        {
            Vector3 moveDirection = _moveDirection.GetDirection(direction).normalized;
            Vector3 startPosition = _golemObject.Rigidbody.position;
            Vector3 targetPosition = startPosition + moveDirection * CubeConfig.CUBE_BASE_LENGTH;
            FixedStepTimer timer = new FixedStepTimer(duration);

            while (!timer.IsCompleted)
            {
                float ratio = timer.Progress;
                float heightRatio = ratio < 0.5f ? ratio * 2f : (1f - ratio) * 2f;

                Vector3 position = Vector3.Lerp(startPosition, targetPosition, ratio);
                position.y += jumpHeight * heightRatio;
                _golemObject.Rigidbody.MovePosition(position);

                yield return timer.Advance();
            }

            _golemObject.Rigidbody.ClearVelocity();
            _golemObject.Rigidbody.position = CubeUtil.GetNormalizedPosition(targetPosition);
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
            float radius = GetRotationRadius(axisLocalPosition, startRotation);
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
            Vector3 finalVelocity = rigidbody.linearVelocity;
            finalVelocity.x = 0f;
            finalVelocity.z = 0f;
            rigidbody.linearVelocity = finalVelocity;
            rigidbody.angularVelocity = Vector3.zero;

            ViewRotation = _moveDirection.GetRotation();
        }

        public IEnumerator ChargeJump()
        {
            if (_chargedHeight > 0f)
                yield break;

            Utils.GetClosestAxisVector(Transform.GetDirections(), Vector3.up, out int index);
            index /= 2;
            Vector3 scaleDirection = new Vector3[] { Vector3.right, Vector3.up, Vector3.forward }[index];

            float bottomDistance = (GetGolemLength(Direction3D.Down) + 0.5f) * CubeConfig.CUBE_BASE_LENGTH;
            float maxHeight = CubeConfig.CUBE_BASE_LENGTH / 2f + (GolemHeight - 1) * CubeConfig.CUBE_BASE_LENGTH;
            Vector3 previousScale = Transform.localScale;

            float duration = GolemHeight * CubeConfig.GolemJumpChargeTime;
            FixedStepTimer timer = new FixedStepTimer(duration);

            while (!timer.IsCompleted)
            {
                float ratio = timer.Progress;

                Transform.localScale = Vector3.one - scaleDirection * ratio / 2f;
                Transform.position += (Transform.localScale[index] - previousScale[index]) * bottomDistance * Vector3.up;
                _chargedHeight = Mathf.Max(maxHeight * ratio, CubeConfig.CUBE_BASE_LENGTH / 2f);

                previousScale = Transform.localScale;

                yield return timer.Advance();
            }
        }

        public IEnumerator RestoreScale()
        {
            if (Transform.localScale == Vector3.one)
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
        /// 지정된 로컬 축 위치에서 파괴되지 않은 큐브 형상까지의 최대 수평 반경(월드 거리)을 구함.
        /// 큐브 중심만으로는 외곽을 놓치므로 스케일/회전을 반영한 여덟 꼭짓점을 XZ 평면에 투영하여 가장 먼 점을 찾음.
        /// 제곱 거리로 최대값을 비교한 뒤 한 번만 제곱근을 취하며, 형상/스케일이 같으면 수직축 회전 중 반경은 일정함.
        /// </summary>
        private float GetRotationRadius(Vector3 axisLocalPosition, Quaternion rotation)
        {
            float maxSqrRadius = 0f;
            float halfLine = CubeConfig.CUBE_BASE_LENGTH * 0.5f;
            Vector3 scale = Transform.lossyScale;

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
                    maxSqrRadius = Mathf.Max(maxSqrRadius, offset.x * offset.x + offset.z * offset.z);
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
    }
}