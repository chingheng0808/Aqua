using Unity.Mathematics;
using UnityEngine;

namespace Aquarium.Fish
{
    /// <summary>逆流姿態的可調參數，由 FishMotor.FlowParams 讀出並限制範圍；角度為弧度。</summary>
    internal struct FishCurrentParams
    {
        public float Response, ReferenceSpeed, Damping, MaxPitch, MaxRoll, ExtraTailBeat;
    }

    /// <summary>逆流姿態狀態：Pose = (出力 0～1, 俯仰弧度, 側傾弧度)，Phase 為額外擺尾相位。</summary>
    internal struct FishCurrentState
    {
        public float3 Pose;
        public float Phase;
    }

    /// <summary>
    /// 水流的視覺反應，不改動導航 Transform。俯仰與側傾以弧度傳給共用頂點變形。
    /// 純數學，單魚（主執行緒）與群游（Burst Job，AQ-40）共用同一公式。
    /// </summary>
    internal static class FishCurrentResponse
    {
        private const float TwoPi = math.PI * 2f;

        /// <summary>魚本地流速 → (出力 0～1, 俯仰弧度, 側傾弧度)。referenceSpeed 須為正值（由 FlowParams 保證）。</summary>
        public static float3 Target(float3 localFlow, float referenceSpeed, float maxPitch, float maxRoll)
        {
            var normalized = localFlow / referenceSpeed;
            var effort = math.saturate(-normalized.z);
            return new float3(effort, -effort * maxPitch, math.clamp(normalized.x, -1f, 1f) * maxRoll);
        }

        /// <summary>與幀率無關的指數平滑；damping、dt 須為非負值。</summary>
        public static float3 Smooth(float3 state, float3 target, float damping, float dt) =>
            math.lerp(state, target, 1f - math.exp(-damping * dt));

        /// <summary>以本步 dt 推進姿態與額外擺尾相位。</summary>
        public static void Tick(ref FishCurrentState state, float3 localFlow, in FishCurrentParams p, float dt)
        {
            if (dt <= 0f) return;
            var target = Target(localFlow * p.Response, p.ReferenceSpeed, p.MaxPitch, p.MaxRoll);
            state.Pose = Smooth(state.Pose, target, p.Damping, dt);
            state.Phase = Repeat(state.Phase + dt * TwoPi * state.Pose.x * p.ExtraTailBeat, TwoPi);
        }

        private static float Repeat(float value, float length) => value - math.floor(value / length) * length;

        // Vector3 版本供 Editor 驗證直接呼叫。
        public static Vector3 Target(Vector3 localFlow, float referenceSpeed, float maxPitch, float maxRoll) =>
            Target((float3)localFlow, referenceSpeed, maxPitch, maxRoll);

        public static Vector3 Smooth(Vector3 state, Vector3 target, float damping, float dt) =>
            Smooth((float3)state, (float3)target, damping, dt);
    }
}
