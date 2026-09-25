using UnityEngine;

namespace Aquarium.Tank
{
    /// <summary>共用的軸對齊水域。座標相對缸底，已扣除玻璃、底砂與水面空隙；Tank 不應旋轉。</summary>
    [DisallowMultipleComponent]
    public sealed class SwimBounds : MonoBehaviour
    {
        [SerializeField] private Vector3 localCenter = new Vector3(0f, 0.239f, 0f);
        [SerializeField] private Vector3 size = new Vector3(0.884f, 0.362f, 0.434f);

        public Bounds WorldBounds
        {
            get
            {
                var scale = transform.lossyScale;
                var absoluteScale = new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
                return new Bounds(transform.position + Vector3.Scale(localCenter, scale), Vector3.Scale(size, absoluteScale));
            }
        }

        public void Configure(Vector3 tankSize, float glassThickness, float substrateHeight, float surfaceGap)
        {
            var bottom = glassThickness + substrateHeight;
            var top = tankSize.y - surfaceGap;
            localCenter = new Vector3(0f, (bottom + top) * 0.5f, 0f);
            size = new Vector3(tankSize.x - 2f * glassThickness, top - bottom, tankSize.z - 2f * glassThickness);
            OnValidate();
        }

        /// <summary>留出魚體與尾鰭的空間，回傳魚中心可活動的範圍。</summary>
        public Bounds GetInsetBounds(float clearance)
        {
            var bounds = WorldBounds;
            var inset = Vector3.one * Mathf.Max(0f, clearance) * 2f;
            bounds.size = Vector3.Max(Vector3.zero, bounds.size - inset);
            return bounds;
        }

        private void OnValidate() => size = Vector3.Max(Vector3.one * 0.001f, size);

        private void OnDrawGizmosSelected()
        {
            var bounds = WorldBounds;
            Gizmos.color = Color.cyan;
            Gizmos.DrawWireCube(bounds.center, bounds.size);
        }
    }
}
