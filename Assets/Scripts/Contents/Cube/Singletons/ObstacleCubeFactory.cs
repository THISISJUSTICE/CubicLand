namespace Commar.CubicLand.Cube
{
    public class ObstacleCubeFactory : ObjectCubeFactory
    {
        private readonly ICubeCollisionHandler _cubeCollisionHandler;

        protected override string LoadKey => "ObstacleCube";

        public ObstacleCubeFactory(IObjectPool objectPool, IAsyncAssetLoader assetLoader, ICubeSpawnEffect spawnEffect,
            ICubeCollisionHandler cubeCollisionHandler, int prewarmCount)
            : base(objectPool, assetLoader, spawnEffect, prewarmCount)
        {
            _cubeCollisionHandler = cubeCollisionHandler;
        }

        protected override void OnCubeInitialized(CubeObject cube)
        {
            base.OnCubeInitialized(cube);

            cube.GetComponent<ObstacleCube>().Initialize(_cubeCollisionHandler);
        }
    }
}