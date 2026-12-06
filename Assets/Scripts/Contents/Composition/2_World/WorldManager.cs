using Commar.CubicLand.Cube;
using Commar.CubicLand.Game;
using Commar.CubicLand.Player;
using UnityEngine;
using VContainer;

namespace Commar.CubicLand.Composition
{
    public class WorldManager : MonoBehaviour
    {
        [SerializeField] private GolemFollower _golemFollower;
        [SerializeField] private PlayerInputController _inputController;

        private IGolemFactory _golemFactory;
        private RandomStatusEnhancer _statusEnhancer;
        private RandomObstacleDropper _randomObstacleDropper;

        [Inject]
        public void Initialize(IGolemFactory golemFactory, RandomStatusEnhancer statusEnhancer, RandomObstacleDropper randomObstacleDropper)
        {
            _golemFactory = golemFactory;
            _statusEnhancer = statusEnhancer;
            _randomObstacleDropper = randomObstacleDropper;
        }

        private void Start()
        {
            MakeTempPlayer();
            DropTempObstacleCubes();
        }

        private void MakeTempPlayer()
        {
            GolemData golemData = new GolemData();
            _statusEnhancer.EnhanceRandomStatus(golemData, 50);

            GolemCore player = _golemFactory.CreateGolem("Player", golemData, CubeSpawnOptions.IMMEDIATE);
            if (player == null)
            {
                Debug.LogError("Failed to create Player Golem", this);
                return;
            }

            player.transform.position = Vector3.up * (player.MotionController.GeometryProvider.GolemHeight + 6) * CubeConfig.CUBE_BASE_LENGTH * 2f;

            _inputController.Initialize(player.MotionController);
            _golemFollower.Initialize(player.gameObject, player.MotionController.GeometryProvider);


        }

        private void DropTempObstacleCubes()
        {
            StartCoroutine(_randomObstacleDropper.DropSequence(
                    originPosition: Vector3.zero,
                    count: 1000,
                    interval: 0.5f,
                    statusPoints: (min: 1, max: 10),
                    cellBounds: new RectInt(-11, -11, 23, 23)));
        }
    }
}