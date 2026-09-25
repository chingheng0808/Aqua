using System.Collections.Generic;
using UnityEngine;

namespace Aquarium.Water
{
    /// <summary>
    /// 一團軸對齊的水體，提供世界座標的 AABB 給水中光學（吸收、散射，AQ-27）使用。
    ///
    /// 只描述範圍，本身不渲染。旋轉會被忽略：魚缸不會歪，AABB 讓 shader 只需要一次 slab 求交。
    /// ExecuteAlways：編輯模式的 Scene／Game 視窗也要看得到水中效果。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class WaterBody : MonoBehaviour
    {
        [Tooltip("水體中心，相對本物件的位置（公尺）")]
        [SerializeField] private Vector3 center;

        [Tooltip("水體尺寸（公尺），會再乘上物件縮放")]
        [SerializeField] private Vector3 size = Vector3.one;

        private static readonly List<WaterBody> active = new List<WaterBody>();

        public Bounds WorldBounds
        {
            get
            {
                var scale = transform.lossyScale;
                var absoluteScale = new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
                return new Bounds(transform.position + Vector3.Scale(center, scale), Vector3.Scale(size, absoluteScale));
            }
        }

        public void Configure(Vector3 localCenter, Vector3 worldSize)
        {
            center = localCenter;
            size = worldSize;
            OnValidate();
        }

        /// <summary>
        /// 取得目前生效的水體範圍。場景目前只有一個魚缸，取第一個啟用中的即可；
        /// 多缸時再改成依攝影機挑選。
        /// </summary>
        public static bool TryGetActive(out Bounds bounds)
        {
            for (var i = active.Count - 1; i >= 0; i--)
            {
                if (active[i] == null)
                {
                    active.RemoveAt(i);
                    continue;
                }
                bounds = active[i].WorldBounds;
                return true;
            }
            bounds = default;
            return false;
        }

        private void OnEnable()
        {
            if (!active.Contains(this)) active.Add(this);
        }

        private void OnDisable() => active.Remove(this);

        private void OnValidate() => size = Vector3.Max(Vector3.one * 0.001f, size);

        private void OnDrawGizmosSelected()
        {
            var bounds = WorldBounds;
            Gizmos.color = new Color(0.2f, 0.7f, 1f);
            Gizmos.DrawWireCube(bounds.center, bounds.size);
        }
    }
}
