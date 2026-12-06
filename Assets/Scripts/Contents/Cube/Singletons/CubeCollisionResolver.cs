using System;
using System.Collections.Generic;
using UnityEngine;

namespace Commar.CubicLand.Cube
{
    public class CubeCollisionResolver : ICubeCollisionResolver, IHitNotifier, IFixedUpdatable
    {
        private readonly HashSet<(GameObject, GameObject)> _hitPairs = new HashSet<(GameObject, GameObject)>();
        private readonly HashSet<(GameObject, GameObject)> _resolvedCollisions = new HashSet<(GameObject, GameObject)>();

        private Action _defferedCollisionAction;
        public event Action<GameObject, Collision> onHit;

        public void FixedUpdate()
        {
            _defferedCollisionAction?.Invoke();
            _defferedCollisionAction = null;
            _hitPairs.Clear();
            _resolvedCollisions.Clear();
        }

        /// <summary>
        /// 충돌 방향마다 피해와 넉백을 한 번 예약함. 접촉 큐브와 넉백을 받는 Rigidbody의 큐브는 서로 다를 수 있음.
        /// </summary>
        public void OnCollision(GameObject gameObject, ICubeMotionAdjuster motionAdjuster, Collision collision, bool onlyCubeCollision)
        {
            if (gameObject == null || motionAdjuster == null || collision == null)
                return;

            CubeObject cubeObject = gameObject.GetComponent<CubeObject>();
            if (cubeObject == null)
                return;

            // TODO: 추후 넉백 테스트해보고, relativeVelocity * mass와 비교하여 더 적절한 계산식으로 수립
            Vector3 impulse = -collision.impulse;
            GameObject otherObject = collision.gameObject;
            CubeObject collisionCube = otherObject.GetComponent<CubeObject>();

            if (collisionCube == null && onlyCubeCollision)
                return;

            (GameObject, GameObject) collisionDirection = (gameObject, otherObject);
            if (!_resolvedCollisions.Add(collisionDirection))
                return;

            CubeData targetData = cubeObject.CubeData;
            CubeData collisionData = collisionCube != null ? collisionCube.CubeData : null;
            Rigidbody rigidbody = cubeObject.Collider.attachedRigidbody;
            CubeObject knockbackCube = rigidbody != null && rigidbody.gameObject != gameObject
                ? rigidbody.GetComponent<CubeObject>() : cubeObject;
            CubeData knockbackData = knockbackCube != null ? knockbackCube.CubeData : null;

            _defferedCollisionAction += () =>
            {
                if (!IsCurrentCube(cubeObject, targetData))
                    return;

                cubeObject.OnDamaged(cubeObject.Mass, impulse, collisionData, CalculateExtraDamage(cubeObject));
                if (!IsCurrentCube(knockbackCube, knockbackData))
                    return;

                if (motionAdjuster is MonoBehaviour actor && (actor == null || !actor.IsEnable()))
                    return;

                motionAdjuster.ApplyKnockback(impulse);
            };

            (GameObject, GameObject) pair = MakePair(gameObject, otherObject);
            _defferedCollisionAction += () =>
            {
                if (_hitPairs.Add(pair))
                    onHit?.Invoke(gameObject, collision);
            };
        }

        /// <summary>
        /// 비활성화된 큐브와 HP가 소진된 큐브를 제외함. 풀에서 다시 활성화돼도 데이터가 바뀌면 이전 충돌의 대상이 아님.
        /// </summary>
        private static bool IsCurrentCube(CubeObject cube, CubeData data)
        {
            return cube != null && cube.gameObject.activeInHierarchy
                && data != null && ReferenceEquals(cube.CubeData, data) && data.StatusValue.HP > 0;
        }

        private (GameObject, GameObject) MakePair(GameObject a, GameObject b)
        {
            if (a.GetInstanceID().CompareTo(b.GetInstanceID()) < 0)
                return (a, b);
            else
                return (b, a);
        }

        private float CalculateExtraDamage(CubeObject cubeObject)
        {
            float extraDamage = 0f;
            if (cubeObject.CubeData is GolemCubeData cubeData)
                extraDamage = cubeData.CalculateExtraDamage();

            return extraDamage;
        }
    }
}