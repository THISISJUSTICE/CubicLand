using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using VContainer;

namespace Commar.CubicLand.Cube
{
    public readonly struct ObstacleDropEntry
    {
        public Vector3 LocalOffset { get; }
        public CubeData CubeData { get; }

        public ObstacleDropEntry(Vector3 localOffset, CubeData cubeData)
        {
            LocalOffset = localOffset;
            CubeData = cubeData;
        }
    }

    public class ObstacleCubeDropper
    {
        private readonly ICubeFactory _obstacleFactory;

        public ObstacleCubeDropper([Key(CubeFactoryKey.Obstacle)] ICubeFactory obstacleFactory)
        {
            _obstacleFactory = obstacleFactory;
        }

        /// <summary>
        /// 로컬 오프셋을 월드 좌표로 변환한 뒤 XZ만 격자에 맞춰 즉시 생성하고 반환함.
        /// 팩토리 초기화 완료 후 호출해야 하며, originRotation은 패턴에만 적용하고 큐브 자체는 기본 회전을 사용함.
        /// 항목 데이터는 생성마다 복제하므로 같은 패턴을 재사용해도 피해와 상태가 공유되지 않음.
        /// </summary>
        public CubeObject Drop(Vector3 originPosition, Quaternion originRotation, ObstacleDropEntry entry)
        {
            if (entry.CubeData == null)
                throw new ArgumentException("투하 항목의 CubeData가 필요합니다.", nameof(entry));

            Vector3 worldPosition = originPosition + originRotation * entry.LocalOffset;
            worldPosition = CubeUtil.GetNormalizedPosition(worldPosition);

            CubeObject cube = _obstacleFactory.CreateCube(entry.CubeData.Clone(), CubeSpawnOptions.IMMEDIATE);
            cube.transform.position = worldPosition;
            cube.transform.rotation = Quaternion.identity;

            // 재사용된 물체도 이전 자세와 운동량 없이 같은 낙하 조건에서 시작함.
            Rigidbody rigidbody = cube.GetComponent<Rigidbody>();
            rigidbody.isKinematic = false;
            rigidbody.ClearVelocity();
            rigidbody.useGravity = true;
            rigidbody.WakeUp();

            return cube;
        }

        /// <summary>
        /// 전달된 자세와 목록 순서대로 투하하며, 필요한 대기 객체는 시퀀스당 한 번 조회하여 재사용함.
        /// 첫 항목은 첫 열거에서 즉시 생성하고, 다음 항목이 있을 때만 interval초(게임 시간)를 기다림.
        /// 실행 중 entries를 변경하지 않아야 하며, 중단 시 이미 생성한 큐브는 유지됨.
        /// </summary>
        public IEnumerator DropSequence(Vector3 originPosition, Quaternion originRotation,
            IReadOnlyList<ObstacleDropEntry> entries, float interval)
        {
            if (entries == null)
                throw new ArgumentNullException(nameof(entries));
            if (interval < 0f || float.IsNaN(interval) || float.IsInfinity(interval))
                throw new ArgumentOutOfRangeException(nameof(interval));

            WaitForSeconds wait = entries.Count > 1 && interval > 0f
                ? GlobalRoot.Instance.YieldCache.GetWaitForSeconds(interval) : null;
            for (int i = 0; i < entries.Count; i++)
            {
                Drop(originPosition, originRotation, entries[i]);

                if (wait != null && i + 1 < entries.Count)
                    yield return wait;
            }
        }
    }
}