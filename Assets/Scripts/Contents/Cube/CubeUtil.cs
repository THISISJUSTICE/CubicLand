using System.Collections;
using UnityEngine;

namespace Commar.CubicLand.Cube
{
    public static class CubeUtil
    {
        public static float CalculateBasicCubeObjectMass()
        {
            return CalcualteCubeObjectMass(new StatusValue(new StatusPoint()));
        }

        public static float CalcualteCubeObjectMass(StatusValue statusValue)
        {
            return CubeConfig.OneCubeMass *
                ((float)statusValue.HP / statusValue.MaxHP * statusValue.Armor * CubeConfig.MassRate + 1f);
        }

        public static float CalculateKnockbackImpulse(float mass, float distance)
        {
            float speedByDeceleration = Mathf.Sqrt(distance * CubeConfig.KnockbackDeceleration);
            float speedByTimeLimit = distance / CubeConfig.MaxKnockbackTime;
            float initialSpeed = Mathf.Max(speedByDeceleration, speedByTimeLimit);

            return mass * initialSpeed;
        }

        public static Vector3 GetValidKnockbackImpulse(Vector3 impulse, float mass)
        {
            float minImpulse = CalculateKnockbackImpulse(mass, CubeConfig.MinKnockbackDistance);
            float maxImpulse = CalculateKnockbackImpulse(mass, CubeConfig.MaxKnockbackDistance);

            Vector2 horizontalImpulse = Utils.ConvertXZVector2(impulse);
            float magnitude = horizontalImpulse.magnitude;

            if (magnitude < minImpulse)
            {
                impulse.x = 0f;
                impulse.z = 0f;
            }
            else if (magnitude > maxImpulse)
            {
                horizontalImpulse = horizontalImpulse.normalized * maxImpulse;
                impulse.x = horizontalImpulse.x;
                impulse.z = horizontalImpulse.y;
            }

            impulse.y = Mathf.Min(impulse.y, CubeConfig.MaxKnockbackDistance);
            return impulse;
        }

        public static float CalculateKnockbackTime(Vector3 linearVelocity)
        {
            float time = Utils.ConvertXZVector2(linearVelocity).magnitude / CubeConfig.KnockbackDeceleration;

            return Mathf.Min(CubeConfig.MaxKnockbackTime, time);
        }

        public static float GetMaxAxisAngleDifference(Quaternion a, Quaternion b)
        {
            Vector3 aEuler = a.eulerAngles;
            Vector3 bEuler = b.eulerAngles;

            float deltaX = Mathf.Abs(Mathf.DeltaAngle(aEuler.x, bEuler.x));
            float deltaY = Mathf.Abs(Mathf.DeltaAngle(aEuler.y, bEuler.y));
            float deltaZ = Mathf.Abs(Mathf.DeltaAngle(aEuler.z, bEuler.z));

            return Mathf.Max(deltaX, deltaY, deltaZ);
        }

        public static float CalculateLiftForce(Rigidbody rigidbody, float height)
        {
            float v = Mathf.Sqrt(Mathf.Abs(2f * Physics.gravity.y * height));
            return v * rigidbody.mass;
        }

        #region Normalize
        public static Vector3 GetNormalizedPosition(Vector3 position)
        {
            position.x = Mathf.Round(position.x / CubeConfig.CUBE_BASE_LENGTH) * CubeConfig.CUBE_BASE_LENGTH;
            position.z = Mathf.Round(position.z / CubeConfig.CUBE_BASE_LENGTH) * CubeConfig.CUBE_BASE_LENGTH;

            return position;
        }

        public static Quaternion GetNormalizedRotation(Quaternion rotation)
        {
            Vector3 eulerAngles = rotation.eulerAngles;
            eulerAngles.x = Mathf.Round(eulerAngles.x / 90f) * 90f;
            eulerAngles.y = Mathf.Round(eulerAngles.y / 90f) * 90f;
            eulerAngles.z = Mathf.Round(eulerAngles.z / 90f) * 90f;

            return Quaternion.Euler(eulerAngles);
        }

        public static void StartNormalizePose(Rigidbody rigidbody, MonoBehaviour actor)
        {
            if (actor != null && actor.IsEnable())
                actor.StartCoroutine(NormalizePoseCoroutine(rigidbody));
        }

        /// <summary>
        /// XZ 위치와 회전을 각 보정량에 비례한 시간 동안 정규화함. Y는 매 물리 스텝의 현재 높이를 유지함.
        /// 보정이 필요한 항목만 목표 자세까지 적용하고, 마지막 명령의 물리 스텝이 끝난 뒤 완료함.
        /// </summary>
        public static IEnumerator NormalizePoseCoroutine(Rigidbody rigidbody)
        {
            Vector3 startPosition = rigidbody.position;
            Vector3 endPosition = GetNormalizedPosition(startPosition);
            float moveDuration = Vector3.Distance(startPosition, endPosition) / CubeConfig.MaxCubeNomalizeDistance * CubeConfig.MaxCubeNomalizeTime;

            const float maxCubeNormalizeAngle = 45f;
            Quaternion startRotation = rigidbody.rotation;
            Quaternion endRotation = GetNormalizedRotation(startRotation);
            float rotateDuration = GetMaxAxisAngleDifference(startRotation, endRotation) / maxCubeNormalizeAngle * CubeConfig.MaxCubeNomalizeTime;

            bool shouldMove = moveDuration > 0f;
            bool shouldRotate = rotateDuration > 0f;
            if (!shouldMove && !shouldRotate)
                yield break;

            float duration = Mathf.Max(moveDuration, rotateDuration);
            float time = 0f;

            while (time < duration)
            {
                time = Mathf.Min(time + Time.fixedDeltaTime, duration);
                if (shouldMove)
                {
                    Vector3 nextPosition = time >= moveDuration ? endPosition : Vector3.Lerp(startPosition, endPosition, time / moveDuration);
                    nextPosition.y = rigidbody.position.y;
                    rigidbody.MovePosition(nextPosition);
                }
                if (shouldRotate)
                    rigidbody.MoveRotation(time >= rotateDuration ? endRotation : Quaternion.Lerp(startRotation, endRotation, time / rotateDuration));
                yield return YieldCache.WaitForFixedUpdate;
            }
        }
        #endregion
    }
}