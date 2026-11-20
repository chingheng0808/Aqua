using UnityEngine;

namespace Aquarium.Fish
{
    internal enum FishAnimationMode { Hover, Cruise, Brake, Turn, Burst }
    internal struct FishAnimationInput
    {
        public float Speed, BodyLength, CruiseSpeed, BurstSpeed, TurnRateDegrees;
        public float Startle, Health, FlowEffort;
        public bool Bursting, Coasting;
    }
    internal struct FishAnimationState
    {
        public bool Initialized;
        public float Clock, Cycles, Phase, Speed, Hover, Brake, Effort, Steer;
        public float Frequency, Amplitude, Open, Stroke, Sway, Fold;
        public FishAnimationMode Mode;
    }
    internal struct FishAnimationPose
    {
        public Vector4 Motion, FinPose, Style;
        public float Phase, Amplitude;
        public FishAnimationMode Mode;
    }
    internal static class FishAnimation
    {
        public static FishAnimationPose Tick(ref FishAnimationState state, FishAnimationInput input,
            FishAnimationProfile profile, float dt, float seed)
        {
            float speed = Mathf.Max(0f, input.Speed), length = Mathf.Max(0.001f, input.BodyLength);
            float cruise = Mathf.Max(0.001f, input.CruiseSpeed), response = Mathf.Max(0.1f, profile.response);
            if (!state.Initialized)
            {
                state.Initialized = true;
                state.Clock = Mathf.Repeat(seed * 0.137f, 9.7f);
                state.Cycles = Mathf.Repeat(seed * 0.173f, 1f);
                state.Phase = Mathf.Repeat(seed * 0.71f, Mathf.PI * 2f);
                state.Speed = speed;
                state.Frequency = Mathf.Max(0f, profile.tailFrequency.x);
                state.Amplitude = Mathf.Max(0f, profile.bodyAmplitude.x);
            }
            // 同一純運算入口可用於 Play、固定步長驗證和預覽；dt=0 不改變已初始化的狀態。
            if (!float.IsFinite(dt) || dt <= 0f) return Pose(state, input, profile);
            dt = Mathf.Min(dt, 0.25f);
            float previousSpeed = state.Speed;
            state.Speed = Smooth(state.Speed, speed, Mathf.Max(0.1f, profile.speedResponse), dt);
            float acceleration = (state.Speed - previousSpeed) / (dt * length);
            float ratio = state.Speed / cruise;
            float hover = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.12f, 0.65f, ratio));
            float brake = Mathf.Clamp01(-acceleration / Mathf.Max(0.1f, profile.brakingDeceleration));
            bool coasting = input.Coasting && !input.Bursting;
            float baseEffort = input.Bursting ? 1f : coasting ? 0f : 0.3f;
            float effort = Mathf.Max(Mathf.Max(baseEffort, Mathf.Clamp01(acceleration / 3f)),
                Mathf.Max(Mathf.Clamp01(input.Startle), Mathf.Clamp01(input.FlowEffort)));
            if (ratio < 0.12f && !input.Bursting) effort *= 0.35f;
            state.Hover = Smooth(state.Hover, hover, response, dt);
            state.Brake = Smooth(state.Brake, brake, response, dt);
            state.Effort = Smooth(state.Effort, effort, response, dt);
            state.Steer = Smooth(state.Steer, Mathf.Clamp(input.TurnRateDegrees / Mathf.Max(1f, profile.steeringRate), -1f, 1f), response, dt);
            float open = Mathf.Lerp(profile.pectoralRest.x, profile.pectoralRest.y, state.Hover) + state.Brake * profile.brakingSpread;
            float stroke = Mathf.Lerp(profile.pectoralStroke.x, profile.pectoralStroke.y, state.Hover);
            float fold = Mathf.Max(0f, Mathf.Lerp(profile.medianFold.x, profile.medianFold.y, state.Hover) - state.Brake * profile.brakingSpread);
            state.Open = Smooth(state.Open, Mathf.Clamp(open, 0f, 1.2f), response, dt);
            state.Stroke = Smooth(state.Stroke, Mathf.Clamp(stroke, 0f, 1.2f), response, dt);
            state.Fold = Smooth(state.Fold, Mathf.Clamp(fold, 0f, 1.2f), response, dt);
            state.Sway = Smooth(state.Sway, Mathf.Max(0f, profile.medianSway) * (1f + 0.5f * Mathf.Clamp01(input.FlowEffort)), response, dt);
            float fast = Mathf.Clamp01((state.Speed - cruise) / Mathf.Max(0.001f, input.BurstSpeed - cruise));
            // 滑行仍有前進速度，魚身擺幅則隨出力衰減。沿用後面的擺幅平滑，避免切換時跳姿態。
            float drive = Mathf.Lerp(coasting ? profile.coastingAmplitude : 0.4f, 1f, effort);
            float vitality = Mathf.Lerp(0.35f, 1f, Mathf.Clamp01(input.Health));
            float amplitude = (Mathf.Lerp(profile.bodyAmplitude.x, profile.bodyAmplitude.y, Mathf.Clamp01(ratio)) +
                Mathf.Max(0f, profile.bodyAmplitude.z - profile.bodyAmplitude.y) * fast) * drive * vitality;
            float frequency = (Mathf.Lerp(profile.tailFrequency.x, profile.tailFrequency.y, Mathf.Clamp01(ratio)) +
                Mathf.Max(0f, profile.tailFrequency.z - profile.tailFrequency.y) * fast) * Mathf.Lerp(0.65f, 1f, state.Effort);
            float previousFrequency = state.Frequency;
            state.Amplitude = Smooth(state.Amplitude, Mathf.Max(0f, amplitude), response, dt);
            state.Frequency = Smooth(state.Frequency, Mathf.Max(0f, frequency), response, dt);
            state.Clock += dt;
            state.Cycles = Mathf.Repeat(state.Cycles + dt * Mathf.Max(0.05f,
                Mathf.Lerp(profile.pectoralFrequency.x, profile.pectoralFrequency.y, state.Hover)) * vitality, 1f);
            state.Phase = Mathf.Repeat(state.Phase + dt * Mathf.PI * 2f * (previousFrequency + state.Frequency) * 0.5f, Mathf.PI * 2f);
            state.Mode = input.Bursting || input.Startle > 0.3f ? FishAnimationMode.Burst :
                state.Brake > 0.2f ? FishAnimationMode.Brake : Mathf.Abs(state.Steer) > 0.2f ? FishAnimationMode.Turn :
                state.Hover > 0.7f ? FishAnimationMode.Hover : FishAnimationMode.Cruise;
            return Pose(state, input, profile);
        }
        internal static float YawRate(Vector3 previous, Vector3 current, float dt)
        {
            if (dt <= 0f || !float.IsFinite(dt)) return 0f;
            previous = Vector3.ProjectOnPlane(previous, Vector3.up);
            current = Vector3.ProjectOnPlane(current, Vector3.up);
            if (previous.sqrMagnitude < 1e-8f || current.sqrMagnitude < 1e-8f) return 0f;
            return Vector3.SignedAngle(previous, current, Vector3.up) / dt;
        }
        private static float Smooth(float from, float to, float response, float dt) => Mathf.Lerp(from, to, 1f - Mathf.Exp(-response * dt));
        private static FishAnimationPose Pose(FishAnimationState state, FishAnimationInput input, FishAnimationProfile profile) => new FishAnimationPose
        {
            Motion = new Vector4(state.Clock, state.Cycles, state.Hover, state.Steer),
            FinPose = new Vector4(state.Open, state.Stroke, state.Sway, state.Fold),
            Style = new Vector4(Mathf.Max(0f, profile.fineFlutter) * (1f + 0.4f * Mathf.Clamp01(input.FlowEffort)),
                Mathf.Max(0f, profile.flagFlutter), Mathf.Max(0f, profile.eyeMotion), Mathf.Max(0f, profile.asymmetry)),
            Phase = state.Phase, Amplitude = state.Amplitude, Mode = state.Mode,
        };
    }
}
