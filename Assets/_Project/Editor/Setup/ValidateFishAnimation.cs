using System;
using Aquarium.Fish;
using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor.Setup
{
    public static class ValidateFishAnimation
    {
        [MenuItem("Aquarium/Validation/Validate Fish Animation")]
        public static void Run()
        {
            var profile = ScriptableObject.CreateInstance<FishAnimationProfile>();
            try
            {
                Require(Mathf.Abs(FishAnimation.YawRate(Vector3.forward, Quaternion.Euler(15f, 0f, 0f) * Vector3.forward, 1f / 60f)) < 0.001f,
                    "純俯仰被誤認為偏航");
                Require(Mathf.Abs(FishAnimation.YawRate(Vector3.forward, Quaternion.Euler(0f, 1.5f, 0f) * Vector3.forward, 1f / 60f) - 90f) < 0.01f,
                    "偏航角速度不正確");
                Require(FishAnimation.YawRate(Vector3.up, Vector3.forward, 1f / 60f) == 0f, "垂直朝向產生不穩定偏航");
                var input = Input(0f); var state = new FishAnimationState();
                var hover = Advance(ref state, input, profile, 2f, 60);
                Require(hover.FinPose.y > 0.2f && state.Cycles > 0f, "懸停時胸鰭沒有持續划水");
                state = new FishAnimationState();
                var cruise = Advance(ref state, Input(0.04f), profile, 2f, 60);
                var braking = Advance(ref state, Input(0f), profile, 0.25f, 60);
                Require(braking.FinPose.x > cruise.FinPose.x + 0.03f, "煞車時胸鰭沒有張開");
                Require(braking.FinPose.w < cruise.FinPose.w, "煞車時背／臀鰭沒有展開");
                input = Input(0.04f); input.TurnRateDegrees = 90f;
                var one = FishAnimation.Tick(ref state, input, profile, 1f / 60f, 1f);
                Require(one.Motion.w > 0f && one.Motion.w < 0.3f, "舵角沒有平滑過渡");
                var turn = Advance(ref state, input, profile, 1f, 60);
                Require(turn.Motion.w > 0.9f, "持續轉彎沒有形成舵角");
                input.TurnRateDegrees = -90f;
                var reverse = Advance(ref state, input, profile, 1f, 60);
                Require(reverse.Motion.w < -0.9f, "反向轉彎沒有反向舵角");
                var clock = state.Clock; var phase = state.Phase; var cycles = state.Cycles;
                FishAnimation.Tick(ref state, Input(0f), profile, 0f, 1f);
                Require(state.Clock == clock && state.Phase == phase && state.Cycles == cycles, "暫停仍推進動作");
                var a = new FishAnimationState(); var b = new FishAnimationState();
                var pa = Advance(ref a, Input(0.04f), profile, 2f, 60, 1f);
                var pb = Advance(ref b, Input(0.04f), profile, 2f, 60, 7f);
                Require(Mathf.Abs(pa.Motion.x - pb.Motion.x) > 0.1f, "不同種子的魚動作完全同步");
                var baseline = new FishAnimationState(); Advance(ref baseline, Input(0.04f), profile, 2f, 120);
                foreach (var fps in new[] { 30, 60 })
                {
                    var candidate = new FishAnimationState(); Advance(ref candidate, Input(0.04f), profile, 2f, fps);
                    Require(Mathf.Abs(candidate.Open - baseline.Open) < 0.003f && Mathf.Abs(candidate.Effort - baseline.Effort) < 0.003f, $"{fps} fps 動作反應不一致");
                    Require(Mathf.Abs(candidate.Frequency - baseline.Frequency) < 0.01f, "尾頻率受幀率影響");
                }
                var transientBaseline = Transition(120, profile);
                foreach (var fps in new[] { 30, 60 })
                {
                    var candidate = Transition(fps, profile);
                    Require(Mathf.Abs(candidate.Open - transientBaseline.Open) < 0.01f &&
                        Mathf.Abs(candidate.Steer - transientBaseline.Steer) < 0.02f, "煞車／轉向過渡受幀率明顯影響");
                }
                var noTime = state;
                FishAnimation.Tick(ref state, input, profile, float.NaN, 1f);
                Require(state.Clock == noTime.Clock && state.Phase == noTime.Phase, "非有限 dt 改變動作");
                for (var i = 0; i < 100; i++) FishAnimation.Tick(ref a, input, profile, 1f / 60f, 1f);
                AllocationValidation.VerifyControls();
                Action tick = () => FishAnimation.Tick(ref a, input, profile, 1f / 60f, 1f);
                tick();
                Require(AllocationValidation.Count(tick, 1000) == 0, "動畫每幀有 GC 配置");
                var healthyState = new FishAnimationState(); var weakState = new FishAnimationState(); var flowState = new FishAnimationState();
                var healthy = Advance(ref healthyState, Input(0.04f), profile, 2f, 60);
                var weakInput = Input(0.04f); weakInput.Health = 0.1f;
                var weak = Advance(ref weakState, weakInput, profile, 2f, 60);
                Require(weak.Amplitude < healthy.Amplitude, "低健康沒有降低魚身出力");
                var flowInput = Input(0.04f); flowInput.FlowEffort = 1f;
                var flowPose = Advance(ref flowState, flowInput, profile, 2f, 60);
                Require(flowPose.FinPose.z > healthy.FinPose.z && flowPose.Style.x > healthy.Style.x,
                    "逆流沒有提高鰭部反應");
                var fast = Input(0.1f); fast.Bursting = true; fast.Startle = 1f;
                var burst = Advance(ref a, fast, profile, 1f, 60);
                Require(burst.Amplitude > pa.Amplitude && a.Frequency > baseline.Frequency, "衝刺／受驚沒有提高魚身出力");
                foreach (var fps in new[] { 30, 60, 120 })
                {
                    var swim = new FishAnimationState();
                    var drive = Input(0.06f);
                    drive.Bursting = true;
                    var powered = Advance(ref swim, drive, profile, 1f, fps);
                    drive.Bursting = false;
                    drive.Coasting = true;
                    var firstGlide = FishAnimation.Tick(ref swim, drive, profile, 1f / fps, 1f);
                    Require(firstGlide.Amplitude > powered.Amplitude * 0.7f, $"{fps} fps：入滑行時擺尾突然消失");
                    var glide = Advance(ref swim, drive, profile, 0.4f, fps);
                    Require(glide.Amplitude < powered.Amplitude * 0.4f, $"{fps} fps：同速滑行時魚身仍大幅擺動");
                    Require(glide.Phase != firstGlide.Phase, $"{fps} fps：滑行時擺尾相位停止");
                    drive.FlowEffort = 1f;
                    var againstCurrent = Advance(ref swim, drive, profile, 0.4f, fps);
                    Require(againstCurrent.Amplitude > powered.Amplitude * 0.75f, $"{fps} fps：滑行抑制蓋過逆流出力");
                    drive.FlowEffort = 0f;
                    Advance(ref swim, drive, profile, 0.4f, fps);
                    drive.Bursting = true;
                    drive.Coasting = false;
                    var restart = Advance(ref swim, drive, profile, 0.4f, fps);
                    Require(restart.Amplitude > powered.Amplitude * 0.75f, $"{fps} fps：恢復推進後擺幅不足");
                }
                Debug.Log("[FishAnimation] 驗證通過：懸停划水、煞車展鰭、左右舵角平滑、暫停、種子差異、30/60/120 fps、衝刺與同速滑行、逆流與恢復出力。");
            }
            finally { UnityEngine.Object.DestroyImmediate(profile); }
        }
        private static FishAnimationState Transition(int fps, FishAnimationProfile profile)
        {
            var state = new FishAnimationState();
            for (var i = 0; i < 3 * fps; i++)
            {
                float t = (float)i / fps;
                var input = Input(t < 1f ? 0.04f : Mathf.Lerp(0.04f, 0f, (t - 1f) * 2f));
                input.TurnRateDegrees = 90f * Mathf.Sin(t);
                FishAnimation.Tick(ref state, input, profile, 1f / fps, 1f);
            }
            return state;
        }
        internal static FishAnimationInput Input(float speed) => new FishAnimationInput
        { Speed = speed, BodyLength = 0.04f, CruiseSpeed = 0.04f, BurstSpeed = 0.1f, Health = 1f };
        private static FishAnimationPose Advance(ref FishAnimationState state, FishAnimationInput input,
            FishAnimationProfile profile, float seconds, int fps, float seed = 1f)
        {
            var pose = new FishAnimationPose();
            for (var i = 0; i < Mathf.RoundToInt(seconds * fps); i++) pose = FishAnimation.Tick(ref state, input, profile, 1f / fps, seed);
            return pose;
        }
        private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    }
}
