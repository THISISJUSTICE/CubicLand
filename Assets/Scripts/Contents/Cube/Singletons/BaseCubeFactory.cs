using System;
using System.Collections.Generic;
using UnityEngine;
using VContainer.Unity;

namespace Commar.CubicLand.Cube
{
    public abstract class BaseCubeFactory : ICubeFactory, IInitializable, IDisposable, IOperationHandle
    {
        protected readonly IObjectPool _objectPool;
        protected readonly IAsyncAssetLoader _assetLoader;
        protected readonly ICubeSpawnEffect _spawnEffect;

        private readonly int _prewarmCount;
        private readonly Dictionary<CubeObject, PooledObjectHandle> _managedCubes = new Dictionary<CubeObject, PooledObjectHandle>();
        private bool _hasStartedInitialization;

        protected GameObject _cubePrefab;

        public OperationResult Result { get; private set; }
        public bool IsCompleted { get; private set; }

        protected abstract string LoadKey { get; }
        protected virtual bool AutoReleaseOnDestroyed => true;

        protected BaseCubeFactory(IObjectPool objectPool, IAsyncAssetLoader assetLoader, ICubeSpawnEffect spawnEffect, int prewarmCount = 0)
        {
            if (prewarmCount < 0)
                throw new ArgumentOutOfRangeException(nameof(prewarmCount));

            _objectPool = objectPool;
            _assetLoader = assetLoader;
            _spawnEffect = spawnEffect;
            _prewarmCount = prewarmCount;
        }

        public virtual async void Initialize()
        {
            if (_hasStartedInitialization)
                return;

            _hasStartedInitialization = true;
            try
            {
                OperationResult<GameObject> result = await _assetLoader.LoadAssetAsync<GameObject>(LoadKey);

                if (!result.IsSuccess)
                {
                    Result = OperationResult.GetFailedResult(result.ErrorMessage);
                    return;
                }

                _cubePrefab = result.Value;
                if (_cubePrefab == null)
                {
                    Result = OperationResult.GetFailedResult($"Cube prefab is missing: {LoadKey}");
                    return;
                }

                if (_prewarmCount > 0)
                    Prewarm();

                Result = new OperationResult(result.IsSuccess, result.ErrorMessage);
            }
            catch (Exception exception)
            {
                Result = OperationResult.GetFailedResult(exception.Message);
            }
            finally
            {
                IsCompleted = true;
            }
        }

        /// <summary>
        /// 같은 인스턴스를 반복 대여하지 않도록 요청한 수만큼 확보한 뒤 한꺼번에 반환함.
        /// 큐브 데이터는 초기화하지 않으며, 도중에 실패해도 이미 확보한 모든 핸들의 반환을 시도함.
        /// </summary>
        private void Prewarm()
        {
            PooledObjectHandle[] handles = new PooledObjectHandle[_prewarmCount];
            int rentedCount = 0;
            Exception failure = null;

            try
            {
                while (rentedCount < handles.Length)
                {
                    PooledObjectHandle handle = _objectPool.Instantiate(_cubePrefab);
                    if (handle == null)
                        throw new InvalidOperationException("The object pool did not return a handle.");

                    handles[rentedCount++] = handle;
                }
            }
            catch (Exception exception)
            {
                failure = exception;
            }

            for (int i = 0; i < rentedCount; i++)
            {
                try
                {
                    _objectPool.Destroy(handles[i]);
                }
                catch (Exception exception)
                {
                    failure ??= exception;
                }
            }

            if (failure != null)
                throw new InvalidOperationException($"Failed to prewarm cube prefab {LoadKey}: {failure.Message}", failure);
        }

        public virtual void Dispose()
        {
            // TODO: Mobile 프로젝트에서 진행한 Addressable 리팩토링 구조 가져오기
            _assetLoader.ReleaseAsset(LoadKey);
        }

        public CubeObject CreateCube(CubeData cubeData, CubeSpawnOptions options)
        {
            PooledObjectHandle handle = _objectPool.Instantiate(_cubePrefab);
            CubeObject cube = handle.GameObject.GetComponent<CubeObject>();
            if (!cube.IsInitialized)
            {
                cube.Initialize(cubeData, CreateCubeTrait());
                OnCubeInitialized(cube);
            }
            else
                cube.Initialize(cubeData);

            if (AutoReleaseOnDestroyed)
                cube.onCubeDestroyed += DestoryCube;

            if (!_managedCubes.ContainsKey(cube))
                _managedCubes.Add(cube, handle);

            if (options.IsAnimating)
                _spawnEffect.Play(cube);

            return cube;
        }

        public virtual void DestoryCube(CubeObject cube)
        {
            cube.onCubeDestroyed -= DestoryCube;

            if (_managedCubes.Remove(cube, out PooledObjectHandle handle))
                _objectPool.Destroy(handle);
            else
                UnityEngine.Object.Destroy(cube.gameObject);
        }

        protected abstract ICubeTrait CreateCubeTrait();

        protected virtual void OnCubeInitialized(CubeObject cube) { }
    }
}