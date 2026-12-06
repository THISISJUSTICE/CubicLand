using Commar.CubicLand.Cube;
using System;
using System.Collections;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Commar.CubicLand.Game
{
    public class RandomObstacleDropper
    {
        private const float DROP_HEIGHT = 30f; // TODO: 추후 조절

        private readonly ObstacleCubeDropper _dropper;
        private readonly RandomStatusEnhancer _statusEnhancer;

        public RandomObstacleDropper(ObstacleCubeDropper dropper, RandomStatusEnhancer statusEnhancer)
        {
            _dropper = dropper;
            _statusEnhancer = statusEnhancer;
        }

        /// <summary>
        /// 첫 열거에서 월드 격자 좌표와 항목별 총 증가 포인트를 추첨하고 HP/Armor 강화를 완료한 목록을 투하함.
        /// cellBounds의 X는 월드 X, Y는 월드 Z이며 최소 경계는 포함하고 최대 경계는 제외함.
        /// 총 포인트는 양 끝값을 포함하며, 중복 셀도 제거하지 않음. 높이는 월드 30이고 간격은 게임 시간(초)임.
        /// 생성과 대기는 투하 시퀀스에 위임하므로 대기 중에는 난수를 추가로 사용하지 않음.
        /// </summary>
        public IEnumerator DropSequence(Vector3 originPosition, int count, float interval, (int min, int max) statusPoints,
            RectInt cellBounds)
        {
            if (count < 0)
                throw new ArgumentOutOfRangeException(nameof(count));
            if (statusPoints.min < 0)
                throw new ArgumentOutOfRangeException(nameof(statusPoints.min));
            if (statusPoints.max < statusPoints.min)
                throw new ArgumentOutOfRangeException(nameof(statusPoints.max));
            if (count > 0 && (cellBounds.width <= 0 || cellBounds.height <= 0
                || (long)cellBounds.x + cellBounds.width > int.MaxValue
                || (long)cellBounds.y + cellBounds.height > int.MaxValue))
                throw new ArgumentOutOfRangeException(nameof(cellBounds));

            ObstacleDropEntry[] entries = new ObstacleDropEntry[count];
            for (int i = 0; i < count; i++)
            {
                int x = Random.Range(cellBounds.xMin, cellBounds.xMax);
                int z = Random.Range(cellBounds.yMin, cellBounds.yMax);
                Vector3 offset = new Vector3(x * CubeConfig.CUBE_BASE_LENGTH, DROP_HEIGHT, z * CubeConfig.CUBE_BASE_LENGTH);
                int point = GetStatusPoints(statusPoints.min, statusPoints.max);
                CubeData cubeData = new CubeData(StatusPoint.Zero);

                _statusEnhancer.EnhanceRandomStatus(cubeData, point);
                entries[i] = new ObstacleDropEntry(offset, cubeData);
            }

            yield return _dropper.DropSequence(originPosition, Quaternion.identity, entries, interval);
        }

        /// <summary>
        /// 음수가 아닌 총 포인트의 양 끝을 포함해 추첨함. 구간을 1만큼 내려 뽑고 복원하여 max + 1의 정수 넘침을 피함.
        /// </summary>
        private int GetStatusPoints(int min, int max)
        {
            return min == max ? min : Random.Range(min - 1, max) + 1;
        }
    }
}