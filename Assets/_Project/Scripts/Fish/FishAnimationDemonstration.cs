using UnityEngine;

namespace Aquarium.Fish
{
    /// <summary>專用對照場景：固定站位，以同一控制器展示共用動作；不決定正式魚群導航。</summary>
    [RequireComponent(typeof(MeshRenderer))]
    public sealed class FishAnimationDemonstration : MonoBehaviour
    {
        public FishProfile profile;
        public float seed = 17;
        public TextMesh statusLabel;
        internal FishAnimationState State { get => state; set => state = value; }
        private FishAnimationState state;
        private MaterialPropertyBlock block;
        private Renderer target;
        public string Mode { get; private set; }
        private void Awake() { target = GetComponent<Renderer>(); block = new MaterialPropertyBlock(); }
        private void Update() => Step(Time.time % 14f, Time.deltaTime);
        public void Step(float time, float dt)
        {
            if (profile == null || profile.Animation == null) return;
            if (target == null) target = GetComponent<Renderer>();
            if (block == null) block = new MaterialPropertyBlock();
            var cruise = profile.CruiseSpeed;
            float speed = time < 2 ? 0 : time < 5 ? cruise : time < 6 ? Mathf.Lerp(cruise, 0, (time - 5) / .6f) : time < 8 ? 0 : time < 12 ? cruise : profile.BurstSpeed;
            float turn = time >= 8 && time < 12 ? (time < 10 ? 75 : -75) : 0;
            bool burst = time >= 4f && time < 4.3f;
            bool coast = time >= 4.3f && time < 5f;
            if (burst) speed = Mathf.Lerp(cruise, profile.BurstSpeed, (time - 4f) / 0.3f);
            if (coast) speed = Mathf.Lerp(profile.BurstSpeed, cruise, (time - 4.3f) / 0.7f);
            var pose = FishAnimation.Tick(ref state, new FishAnimationInput { Speed = speed, BodyLength = profile.BodyLength,
                CruiseSpeed = cruise, BurstSpeed = profile.BurstSpeed, TurnRateDegrees = turn, Bursting = burst || time >= 12, Coasting = coast, Health = 1 }, profile.Animation, dt, seed);
            Mode = coast ? "Glide" : pose.Mode.ToString();
            if (statusLabel != null) statusLabel.text = profile.name.Replace("FishProfile_", "") + " / " + Mode;
            target.GetPropertyBlock(block);
            if (profile.Appearance != null) profile.Appearance.WriteTo(block);
            block.SetVector("_FishKitMotion", pose.Motion); block.SetVector("_FishKitFinPose", pose.FinPose);
            block.SetVector("_FishKitStyle", pose.Style); block.SetVector("_FishKitEnvelope", profile.Animation.ShaderEnvelope);
            block.SetFloat("_FishKitSteering", profile.Animation.finSteering); block.SetFloat("_WaveLength", profile.Animation.wavelength);
            block.SetFloat("_Phase", pose.Phase); block.SetFloat("_Amplitude", profile.WaveAmplitude * pose.Amplitude);
            block.SetFloat("_TurnBend", pose.Motion.w * profile.MaxTurnBend); block.SetVector("_CurrentPose", Vector4.zero);
            block.SetVector("_Individual", new Vector4(0, 1, 1, 0)); block.SetVector("_Individual2", new Vector4(1, 0, profile.MeshScale, 0));
            block.SetFloat("_FishMaskMode", 1); target.SetPropertyBlock(block);
        }
    }
}
