using System;
using UnityEngine;

namespace Commar.CubicLand.Cube
{
    [RequireComponent(typeof(MeshRenderer), typeof(BoxCollider))]
    public class CubeObject : MonoBehaviour
    {
        private BoxCollider _collider;
        private MeshRenderer _meshRenderer;
        private ICubeTrait _cubeTrait;

        public event Action<CubeObject> onCubeDestroyed;
        public event Action onMassChanged;

        public CubeData CubeData { get; private set; }
        public float Mass { get; private set; }
        public Collider Collider => _collider;
        internal bool IsInitialized => _cubeTrait != null;

        private void Awake()
        {
            _meshRenderer = GetComponent<MeshRenderer>();
            _collider = GetComponent<BoxCollider>();
            _collider.size = Vector3.one * (CubeConfig.CUBE_BASE_LENGTH - Physics.defaultContactOffset * 4f);
        }

        private void OnDestroy()
        {
            onCubeDestroyed = null;
            onMassChanged = null;
        }

        internal void Initialize(CubeData cubeData, ICubeTrait cubeTrait)
        {
            _cubeTrait = cubeTrait;
            _cubeTrait.SetMeshRenderer(_meshRenderer);
            Initialize(cubeData);
        }

        public void Initialize(CubeData cubeData)
        {
            CubeData = cubeData;
            UpdateCubeObject();
        }

        public int ApplyDamage(float selfMass, Vector3 impulse, CubeData collider, float extraDamage)
        {
            if (CubeData == null)
                return 0;

            int prevHP = CubeData.StatusValue.HP;

            if (collider != null)
                CubeData.ApplyDamage(selfMass, impulse, collider, extraDamage);
            else
                CubeData.ApplyDamage(selfMass, impulse);

            int changedHP = prevHP - CubeData.StatusValue.HP;

            if (changedHP == 0)
                return 0;

            UpdateCubeObject();

            if (CubeData.StatusValue.HP <= 0)
                onCubeDestroyed?.Invoke(this);

            return changedHP;
        }

        public void UpdateCubeObject()
        {
            if (CubeData == null)
                return;

            float prevMass = Mass;
            Mass = _cubeTrait.CalculateMass(CubeData.StatusValue);
            _meshRenderer.SetPropertyBlock(_cubeTrait.BuildPropertyBlock(CubeData));

            if (prevMass != Mass)
                onMassChanged?.Invoke();
        }
    }
}