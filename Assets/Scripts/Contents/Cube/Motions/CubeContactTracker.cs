using System.Collections.Generic;
using UnityEngine;

namespace Commar.CubicLand.Cube
{
    internal sealed class CubeContactTracker
    {
        private readonly Dictionary<GameObject, int> _contacts = new Dictionary<GameObject, int>();

        /// <summary>
        /// 복합 콜라이더의 접촉을 본체 단위로 묶음. 접점 수와 관계없이 Enter 한 번에 한 건만 등록함.
        /// </summary>
        public bool Register(Collider collider)
        {
            GameObject other = GetContactObject(collider);
            if (other == null || !other.activeInHierarchy)
                return false;

            _contacts.TryGetValue(other, out int count);
            _contacts[other] = count + 1;
            return count == 0;
        }

        public void Unregister(Collider collider)
        {
            GameObject other = GetContactObject(collider);
            if (other == null || !_contacts.TryGetValue(other, out int count))
                return;

            if (count == 1)
                _contacts.Remove(other);
            else
                _contacts[other] = count - 1;
        }

        public bool IsTouching(GameObject other)
        {
            return other != null && other.activeInHierarchy && _contacts.ContainsKey(other);
        }

        public void Clear()
        {
            _contacts.Clear();
        }

        private static GameObject GetContactObject(Collider collider)
        {
            if (collider == null)
                return null;

            Rigidbody body = collider.attachedRigidbody;
            return body != null ? body.gameObject : collider.gameObject;
        }
    }
}