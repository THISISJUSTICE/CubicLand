namespace Commar.CubicLand.Cube
{
    public abstract class ObjectCubeFactory : BaseCubeFactory
    {
        public ObjectCubeFactory(IObjectPool objectPool, IAsyncAssetLoader assetLoader, ICubeSpawnEffect spawnEffect, int prewarmCount = 0)
            : base(objectPool, assetLoader, spawnEffect, prewarmCount)
        { }

        protected override ICubeTrait CreateCubeTrait()
        {
            return new ObjectCubeTrait();
        }
    }
}