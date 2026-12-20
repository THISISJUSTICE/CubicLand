using System;
using System.Collections.Generic;
using UnityEngine;

namespace Commar.CubicLand.Cube
{
    internal sealed class GolemGroundDistanceProbe
    {
        private const int BOX_CAST_HIT_BUFFER_SIZE = 32;
        private const int GROUND_LAYER_MASK = ~0;
        private const float MAX_GROUND_DISTANCE = 100f;

        private readonly IGolemObject _golemObject;
        private readonly IGolemGeometryProvider _geometryProvider;
        private readonly Component _context;

        private readonly List<GolemCubeData> _visibleCubes = new List<GolemCubeData>();
        private RaycastHit[] _hits = new RaycastHit[BOX_CAST_HIT_BUFFER_SIZE];
        private readonly Collider[] _overlaps = new Collider[BOX_CAST_HIT_BUFFER_SIZE];
        private readonly List<BoxCollider> _partColliders = new List<BoxCollider>();

        private bool _loggedMissingCollider;
        private bool _isLoggedCastOverflow;

        internal GolemGroundDistanceProbe(IGolemObject golemObject, IGolemGeometryProvider geometryProvider, Component context)
        {
            _golemObject = golemObject;
            _geometryProvider = geometryProvider;
            _context = context;
        }

        public bool GetGroundDistance(out float distance)
        {
            distance = float.PositiveInfinity;

            Rigidbody rigidbody = _golemObject?.Rigidbody;
            if (rigidbody == null)
            {
                Debug.LogError($"{nameof(GolemGroundDistanceProbe)} cannot query ground without a Rigidbody.", _context);
                return false;
            }

            if (_geometryProvider == null)
            {
                Debug.LogError($"{nameof(GolemGroundDistanceProbe)} cannot query ground without a geometry provider.", _context);
                return false;
            }

            _geometryProvider.FindVisibleCubeDatas(Direction3D.Down, _visibleCubes);

            bool foundCollider = false;
            bool foundGround = false;
            for (int i = 0; i < _visibleCubes.Count; i++)
            {
                BoxCollider collider = _golemObject.FindCube(_visibleCubes[i].shapePoisition)?.Collider as BoxCollider;
                if (!IsUsableSelfCollider(collider, rigidbody))
                    continue;

                if (!TryGetFaceCastShape(collider, out Vector3 center, out Vector3 halfExtents,
                    out Quaternion orientation, out float distanceOffset))
                    continue;

                foundCollider = true;

                int hitCount = Physics.BoxCastNonAlloc(center, halfExtents, Vector3.down, _hits,
                    orientation, MAX_GROUND_DISTANCE, GROUND_LAYER_MASK, QueryTriggerInteraction.Ignore);

                if (hitCount >= _hits.Length && !_isLoggedCastOverflow)
                {
                    _isLoggedCastOverflow = true;
                    Debug.LogWarning($"{nameof(GolemGroundDistanceProbe)} filled its box cast hit buffer. Ground distance may be inaccurate.", _context);
                }

                for (int hitIndex = 0; hitIndex < hitCount; hitIndex++)
                {
                    RaycastHit hit = _hits[hitIndex];
                    if (!IsValidGroundHit(hit.collider, rigidbody))
                        continue;

                    if (float.IsNaN(hit.distance) || float.IsInfinity(hit.distance))
                        continue;

                    distance = Mathf.Min(distance, Mathf.Max(0f, hit.distance + distanceOffset));
                    foundGround = true;
                }
            }

            if (!foundCollider)
            {
                if (!_loggedMissingCollider)
                {
                    _loggedMissingCollider = true;
                    Debug.LogWarning($"{nameof(GolemGroundDistanceProbe)} could not find an active visible BoxCollider owned by its Rigidbody.", _context);
                }
            }
            else
                _loggedMissingCollider = false;

            return foundGround;
        }

        /// <summary>
        /// 축소 직후부터 예정된 Y 이동까지의 영역에 하강을 제한할 물체가 있을 때만 파츠별로 검사함.
        /// 물리 동기화 전이므로 새 스케일의 월드 범위는 각 박스의 세 반축을 투영해 구함.
        /// </summary>
        public float GetSupportYOffset(float offset, float previousScaleRatio)
        {
            _partColliders.Clear();

            Rigidbody rigidbody = _golemObject.Rigidbody;
            Bounds bounds = default;

            foreach (GolemCubeData cube in _golemObject.StructureData.CubeDatas.Values)
            {
                if (cube.IsBreaked)
                    continue;

                BoxCollider box = _golemObject.FindCube(cube.shapePoisition)?.Collider as BoxCollider;
                if (!IsUsableSelfCollider(box, rigidbody))
                    continue;

                Matrix4x4 matrix = box.transform.localToWorldMatrix;
                Vector3 size = box.size;
                Vector3 worldSize = matrix.MultiplyVector(Vector3.right * size.x).Abs()
                    + matrix.MultiplyVector(Vector3.up * size.y).Abs()
                    + matrix.MultiplyVector(Vector3.forward * size.z).Abs();
                Bounds part = new Bounds(matrix.MultiplyPoint3x4(box.center), worldSize);

                if (_partColliders.Count == 0)
                    bounds = part;
                else
                    bounds.Encapsulate(part);

                _partColliders.Add(box);
            }

            if (_partColliders.Count == 0)
                return offset;

            bounds.Encapsulate(bounds.min + Vector3.up * offset);

            int count = Physics.OverlapBoxNonAlloc(bounds.center, bounds.extents, _overlaps,
                Quaternion.identity, GROUND_LAYER_MASK, QueryTriggerInteraction.Ignore);
            bool needsCast = count == _overlaps.Length;

            for (int i = 0; i < count && !needsCast; i++)
            {
                Collider candidate = _overlaps[i];
                // 전체 상단이 목표 최하단 이하인 바닥은 어느 파츠의 하강도 제한하지 않음.
                needsCast = IsValidGroundHit(candidate, rigidbody) && candidate.bounds.max.y > bounds.min.y + 0.0001f;
            }

            if (!needsCast)
                return offset;

            float result = offset;
            float pivotY = rigidbody.transform.position.y;

            foreach (BoxCollider box in _partColliders)
            {
                if (!TryGetFaceCastShape(box, out Vector3 center, out Vector3 halfExtents,
                    out Quaternion orientation, out float lift, previousScaleRatio, pivotY))
                    continue;

                int hits;
                while (true)
                {
                    hits = Physics.BoxCastNonAlloc(center, halfExtents, Vector3.down, _hits,
                        orientation, lift - offset, GROUND_LAYER_MASK, QueryTriggerInteraction.Ignore);
                    if (hits < _hits.Length)
                        break;
                    Array.Resize(ref _hits, _hits.Length * 2);
                }

                for (int i = 0; i < hits; i++)
                {
                    RaycastHit hit = _hits[i];
                    // 시작부터 겹친 벽은 실제 윗면이 아닌 캐스트 반대 방향 법선을 반환할 수 있음.
                    if (!(hit.distance > 0f) || hit.normal.y < CubeConfig.MINIMUM_GROUND_NORMAL_DOT
                        || !IsValidGroundHit(hit.collider, rigidbody))
                        continue;

                    // 각 하단 기준 변위 중 가장 큰 값이 모든 지지면을 통과하지 않는 최소 높이임.
                    result = Mathf.Max(result, lift - hit.distance);
                }
            }

            return result;
        }

        public void Clear()
        {
            _visibleCubes.Clear();
            _partColliders.Clear();
        }

        private bool IsUsableSelfCollider(BoxCollider collider, Rigidbody rigidbody)
        {
            return collider != null && collider.enabled && collider.gameObject.activeInHierarchy
                && !collider.isTrigger && collider.attachedRigidbody == rigidbody;
        }

        private bool IsValidGroundHit(Collider collider, Rigidbody rigidbody)
        {
            if (collider == null || collider.isTrigger
                || collider.attachedRigidbody == rigidbody)
                return false;

            return !collider.transform.IsChildOf(rigidbody.transform);
        }

        private bool TryGetFaceCastShape(BoxCollider collider, out Vector3 center, out Vector3 halfExtents,
            out Quaternion orientation, out float distanceOffset, float? previousScaleRatio = null, float pivotY = 0f)
        {
            Transform colliderTransform = collider.transform;
            orientation = colliderTransform.rotation;

            Vector3 scale = colliderTransform.lossyScale.Abs();
            Vector3 boxHalfExtents = Vector3.Scale(collider.size * 0.5f, scale);
            Vector3 localDown = Quaternion.Inverse(orientation) * Vector3.down;

            int faceAxis = 0;
            float closestAxisDot = Mathf.Abs(localDown.x);
            if (Mathf.Abs(localDown.y) > closestAxisDot)
            {
                faceAxis = 1;
                closestAxisDot = Mathf.Abs(localDown.y);
            }
            if (Mathf.Abs(localDown.z) > closestAxisDot)
                faceAxis = 2;

            Vector3 localFaceNormal = Vector3.zero;
            localFaceNormal[faceAxis] = localDown[faceAxis] >= 0f ? 1f : -1f;
            Vector3 faceNormal = orientation * localFaceNormal;

            float separation = Physics.defaultContactOffset;
            float castHalfThickness = separation * 0.5f;
            float faceExtent = boxHalfExtents[faceAxis];

            halfExtents = boxHalfExtents;
            halfExtents[faceAxis] = castHalfThickness;
            if (previousScaleRatio.HasValue)
            {
                // 스케일 변경 전후의 하단 중 높은 쪽을 기준으로 캐스트를 시작해, 형상 변경 중 통과한 지지면도 검사함.
                // 검사 폭을 조금 줄여 파츠 모서리에만 닿는 옆면이 검출되는 것을 줄임.
                Vector3 bottom = colliderTransform.TransformPoint(collider.center) + faceNormal * faceExtent;
                distanceOffset = Mathf.Max(0f, (bottom.y - pivotY) * (previousScaleRatio.Value - 1f)) + separation;
                center = bottom - faceNormal * castHalfThickness + Vector3.up * distanceOffset;
                halfExtents *= 0.9999f;
                halfExtents[faceAxis] = castHalfThickness;
            }
            else
            {
                center = colliderTransform.position + faceNormal * (faceExtent + castHalfThickness + separation);
                distanceOffset = Mathf.Max(0f, Vector3.Dot(faceNormal, Vector3.down)) * (castHalfThickness * 2f + separation);
            }

            return IsFinite(center) && IsFinite(halfExtents)
                && halfExtents.x > 0f && halfExtents.y > 0f && halfExtents.z > 0f;
        }

        private bool IsFinite(Vector3 value)
        {
            return !float.IsNaN(value.x) && !float.IsInfinity(value.x)
                && !float.IsNaN(value.y) && !float.IsInfinity(value.y)
                && !float.IsNaN(value.z) && !float.IsInfinity(value.z);
        }
    }
}