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

        /// <summary>
        /// 기준 평지에서 매 물리 스텝마다 감속한 뒤 이동하는 거리를 합산해 필요한 초기 충격량을 역산함.
        /// 정지 전까지 n스텝으로 이동 가능한 최대 거리는 감속도 * 스텝 시간² * n(n+1)/2임.
        /// 이 거리로 구한 이동 스텝 수와 시간 제한 중 짧은 쪽에 맞춰 평균 속력 손실을 보상함.
        /// </summary>
        public static float CalculateKnockbackImpulse(float mass, float distance)
        {
            if (distance <= 0f)
                return 0f;

            float step = Time.fixedDeltaTime;
            float speedLoss = CubeConfig.KnockbackGroundDeceleration * step;
            // 대기 시간 계산 전에 이미 진행한 첫 물리 스텝도 이동 거리에 포함함.
            int steps = 1 + Mathf.RoundToInt(CubeConfig.MaxKnockbackTime / step);
            if (speedLoss > 0f)
            {
                int stopSteps = Mathf.CeilToInt(Mathf.Sqrt(0.25f + 2f * distance / (speedLoss * step)) - 0.5f);
                steps = Mathf.Min(steps, stopSteps);
            }

            float initialSpeed = distance / (steps * step) + speedLoss * (steps + 1) * 0.5f;

            return mass * initialSpeed;
        }

        public static Vector3 GetValidKnockbackImpulse(Vector3 impulse, float mass)
        {
            float minImpulse = CalculateKnockbackImpulse(mass, CubeConfig.MinKnockbackDistance);
            float maxImpulse = CalculateKnockbackImpulse(mass, CubeConfig.MaxKnockbackDistance);

            for (int i = 0; i < 3; i++)
            {
                if (Mathf.Abs(impulse[i]) >= minImpulse)
                    return Vector3.ClampMagnitude(impulse, maxImpulse);
            }

            return Vector3.zero;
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