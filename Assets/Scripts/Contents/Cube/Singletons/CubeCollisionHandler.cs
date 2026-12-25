using System;
using System.Collections.Generic;
using UnityEngine;

namespace Commar.CubicLand.Cube
{
    public class CubeCollisionHandler : ICubeCollisionHandler, IHitNotifier, IFixedUpdatable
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
        /// 접촉은 콜백당 한 건만 등록하고 피해는 충돌한 파츠별로 예약함.
        /// 첫 접촉에서 피해가 발생하면 파츠별 추가 충격량 중 가장 큰 값만 원본 충격에 더해 본체에 한 번 적용함.
        /// </summary>
        public void HandleCollisionEnter(GameObject gameObject, ICubeMotionAdjuster motionAdjuster, Collision collision, bool isCompoundBody)
        {
            if (gameObject == null || motionAdjuster == null || collision == null)
                return;

            CubeObject knockbackCube = gameObject.GetComponent<CubeObject>();
            if (knockbackCube == null)
                return;

            Collider other = collision.collider;
            bool isFirstContact = false;
            _defferedCollisionAction += () => isFirstContact = motionAdjuster.RegisterContact(other);

            GameObject otherObject = collision.gameObject;
            CubeObject collisionCube = otherObject.GetComponent<CubeObject>();

            // TODO: 추후 넉백 테스트해보고, relativeVelocity * mass와 비교하여 더 적절한 계산식으로 수립
            Vector3 impulse = -collision.impulse;
            CubeData knockbackData = knockbackCube.CubeData;
            CubeData collisionData = collisionCube != null ? collisionCube.CubeData : null;
            bool isDamageApplied = false;
            float additionalImpulse = 0f;

            Action<float> onDamageAppliedCallback = bonusImpulse =>
            {
                isDamageApplied = true;
                additionalImpulse += bonusImpulse;
            };
            Action notifyHitCallback = null;

            if (isCompoundBody)
            {
                for (int i = 0; i < collision.contactCount; ++i)
                {
                    CubeObject part = collision.GetContact(i).thisCollider.GetComponent<CubeObject>();
                    notifyHitCallback += ScheduleDamage(part, collision, collisionData, impulse, onDamageAppliedCallback);
                }
            }
            else
                notifyHitCallback = ScheduleDamage(knockbackCube, collision, collisionData, impulse, onDamageAppliedCallback);

            if (notifyHitCallback == null)
                return;

            _defferedCollisionAction += () =>
            {
                if (!isFirstContact || !isDamageApplied || !IsCurrentCube(knockbackCube, knockbackData))
                    return;

                if (motionAdjuster is MonoBehaviour actor && (actor == null || !actor.IsEnable()))
                    return;

                if (additionalImpulse > 0f && impulse.sqrMagnitude > 0f)
                    impulse += impulse.normalized * additionalImpulse;

                motionAdjuster.ApplyKnockback(impulse);
            };

            _defferedCollisionAction += notifyHitCallback;
        }

        public void HandleCollisionExit(ICubeMotionAdjuster motionAdjuster, Collider other)
        {
            _defferedCollisionAction += () => motionAdjuster?.UnregisterContact(other);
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

        /// <summary>
        /// 피해는 실행 시점에 대상이 유효할 때만 적용하고, 넉백 이후에 실행할 충돌 알림을 반환함.
        /// 실제 HP 감소 비율에 따른 추가 거리를 피격 직전 질량으로 환산하고, 피해가 있으면 추가 충격량이 0이어도 알림.
        /// </summary>
        private Action ScheduleDamage(CubeObject cubeObject, Collision collision, CubeData collisionData, Vector3 impulse,
            Action<float> onDamageAppliedCallback)
        {
            if (cubeObject == null)
                return null;

            GameObject target = cubeObject.gameObject;
            GameObject otherObject = collision.gameObject;
            if (!_resolvedCollisions.Add((target, otherObject)))
                return null;

            CubeData targetData = cubeObject.CubeData;
            _defferedCollisionAction += () =>
            {
                if (!IsCurrentCube(cubeObject, targetData))
                    return;

                // 피해로 질량이 바뀌거나 파츠가 풀에 반환되기 전에 계산 기준을 저장함.
                int maxHP = targetData.StatusValue.MaxHP;
                float mass = cubeObject.Mass;
                int damage = cubeObject.ApplyDamage(mass, impulse, collisionData, CalculateExtraDamage(cubeObject));
                if (damage < 1)
                    return;

                float damageRatio = (float)damage / maxHP;
                float bonusDistance = Mathf.InverseLerp(CubeConfig.MinBonusKnockbackDamageRatio, 1f, damageRatio)
                    * CubeConfig.MaxBonusKnockbackDistance;
                float bonusImpulse = bonusDistance > 0f ? CubeUtil.CalculateKnockbackImpulse(mass, bonusDistance) : 0f;

                onDamageAppliedCallback?.Invoke(bonusImpulse);
            };

            (GameObject, GameObject) pair = MakePair(target, otherObject);
            return () =>
            {
                if (_hitPairs.Add(pair))
                    onHit?.Invoke(target, collision);
            };
        }
    }
}