using UnityEngine;

namespace Aquarium.Fish
{
    /// <summary>
    /// 一條魚的健康（AQ-110）：由水質模型推進，外觀（AQ-113）與存檔（AQ-116）讀取。
    /// Inspector 可以直接設定，方便測試單條魚的變化。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class FishHealth : MonoBehaviour
    {
        [Tooltip("0 = 非常虛弱、1 = 健康")]
        [Range(0f, 1f)] [SerializeField] private float health = 1f;

        public float Value
        {
            get => health;
            set => health = Mathf.Clamp01(value);
        }

        // 魚群每幀讀取這個值（限制速度、傳給 shader，AQ-113）；在登記之後才加上時通知魚群。
        private void OnEnable()
        {
            if (TryGetComponent<FishAgent>(out var agent) && agent.School != null) agent.School.AttachHealth(agent, this);
        }

        /// <summary>個體差異（0～1），由 FishAgent 的種子決定：同一條魚每次都一樣。</summary>
        public float Hardiness
        {
            get
            {
                var seed = TryGetComponent<FishAgent>(out var agent) ? agent.Seed : 0;
                var h = (uint)seed * 2654435761u;
                h ^= h >> 16;
                return (h & 0xFFFF) / 65535f;
            }
        }
    }
}
