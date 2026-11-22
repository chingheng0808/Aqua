using System;
using System.Collections.Generic;
using System.IO;
using Aquarium.Fish;
using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor.Setup
{
    /// <summary>固定站位展示正式控制器的巡航、煞車、懸停、左右轉向；不改導航或存檔。</summary>
    public static class PreviewFishAnimation
    {
        [MenuItem("Aquarium/Capture Fish Animation Preview")]
        public static void Capture()
        {
            if (!EditorApplication.isPlaying) throw new InvalidOperationException("請先在魚類預覽場景按 Play。");
            FishMotor fish = null;
            var motors = UnityEngine.Object.FindObjectsByType<FishMotor>();
            foreach (var motor in motors)
                if (motor.Profile != null && motor.Profile.Animation != null && (fish == null || motor.transform.position.y > fish.transform.position.y)) fish = motor;
            if (fish == null) throw new InvalidOperationException("場景沒有已設定動畫的魚。");
            var renderer = fish.GetComponent<Renderer>();
            var saved = new MaterialPropertyBlock(); renderer.GetPropertyBlock(saved);
            var block = new MaterialPropertyBlock(); renderer.GetPropertyBlock(block);
            var hidden = new List<Renderer>();
            var camera = Camera.main;
            var position = camera.transform.position; var rotation = camera.transform.rotation;
            var fov = camera.fieldOfView; var near = camera.nearClipPlane;
            var brain = camera.GetComponent<Unity.Cinemachine.CinemachineBrain>();
            var brainEnabled = brain != null && brain.enabled;
            var paused = EditorApplication.isPaused;
            var profile = fish.Profile; var animation = profile.Animation;
            var state = new FishAnimationState();
            var input = new FishAnimationInput
            {
                BodyLength = fish.BodyLength, CruiseSpeed = profile.CruiseSpeed * fish.Individual.Size,
                BurstSpeed = profile.BurstSpeed * fish.Individual.Size, Health = 1f,
            };
            const string folder = "Screenshots/FishAnimationPreviewFrames";
            Directory.CreateDirectory(folder);
            try
            {
                EditorApplication.isPaused = true;
                foreach (var motor in motors)
                    if (motor != fish && motor.TryGetComponent<Renderer>(out var other) && other.enabled) { hidden.Add(other); other.enabled = false; }
                if (brain != null) brain.enabled = false;
                camera.transform.position = fish.transform.position + fish.transform.right * 0.115f + Vector3.up * 0.009f;
                camera.transform.rotation = Quaternion.LookRotation(fish.transform.position - camera.transform.position);
                camera.fieldOfView = 28f; camera.nearClipPlane = 0.003f;
                input.Speed = input.CruiseSpeed;
                for (var i = 0; i < 120; i++) FishAnimation.Tick(ref state, input, animation, 1f / 60f, 17f);
                for (var frame = 0; frame < 96; frame++)
                {
                    float time = frame / 12f;
                    input.Speed = time < 2f ? input.CruiseSpeed : time < 3f ? Mathf.Lerp(input.CruiseSpeed, 0f, (time - 2f) / 0.6f) : time < 5f ? 0f : input.CruiseSpeed * 0.8f;
                    input.TurnRateDegrees = time >= 5f ? 60f * Mathf.Sin((time - 5f) * Mathf.PI / 1.5f) : 0f;
                    var pose = FishAnimation.Tick(ref state, input, animation, 1f / 12f, 17f);
                    block.SetVector("_FishKitMotion", pose.Motion);
                    block.SetVector("_FishKitFinPose", pose.FinPose);
                    block.SetVector("_FishKitStyle", pose.Style);
                    block.SetVector("_FishKitEnvelope", animation.ShaderEnvelope);
                    block.SetFloat("_FishKitSteering", animation.finSteering);
                    block.SetFloat("_WaveLength", animation.wavelength);
                    block.SetFloat("_Phase", pose.Phase);
                    block.SetFloat("_Amplitude", profile.WaveAmplitude * pose.Amplitude);
                    block.SetFloat("_TurnBend", pose.Motion.w * profile.MaxTurnBend);
                    block.SetVector("_CurrentPose", Vector4.zero);
                    renderer.SetPropertyBlock(block);
                    Aquarium.Editor.CaptureScreenshot.Capture();
                    File.Copy("Screenshots/latest.png", $"{folder}/frame_{frame:D3}.png", true);
                }
                Debug.Log("[FishAnimation] 已輸出 96 影格：0–2 秒巡航、2–3 秒煞車、3–5 秒懸停、5–8 秒左右轉向；固定站位，不是導航錄影。");
            }
            finally
            {
                renderer.SetPropertyBlock(saved);
                foreach (var other in hidden) other.enabled = true;
                camera.transform.SetPositionAndRotation(position, rotation);
                camera.fieldOfView = fov; camera.nearClipPlane = near;
                if (brain != null) brain.enabled = brainEnabled;
                EditorApplication.isPaused = paused;
            }
        }
    }
}
