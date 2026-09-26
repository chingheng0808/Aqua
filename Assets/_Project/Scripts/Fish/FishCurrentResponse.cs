using UnityEngine;

namespace Aquarium.Fish
{
    /// <summary>水流的視覺反應，不改動導航 Transform。俯仰與側傾以弧度傳給共用頂點變形。</summary>
    internal static class FishCurrentResponse
    {
        /// <summary>魚本地流速 → (出力 0～1, 俯仰弧度, 側傾弧度)。上限角度以弧度傳入，由 FishMotor 的 Inspector 設定。</summary>
        public static Vector3 Target(Vector3 localFlow, float referenceSpeed, float maxPitch, float maxRoll)
        {
            var normalized = localFlow / Mathf.Max(0.01f, referenceSpeed);
            var effort = Mathf.Clamp01(-normalized.z);
            return new Vector3(effort, -effort * maxPitch, Mathf.Clamp(normalized.x, -1f, 1f) * maxRoll);
        }

        public static Vector3 Smooth(Vector3 state, Vector3 target, float damping, float dt) =>
            Vector3.Lerp(state, target, 1f - Mathf.Exp(-Mathf.Max(0f, damping) * Mathf.Max(0f, dt)));
    }
}
