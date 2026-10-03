using System;
using System.IO;
using System.Reflection;
using Aquarium.Audio;
using UnityEditor;
using UnityEngine;
using UnityEngine.Audio;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 產生水族箱聲景的資產（AQ-135）：
    /// Art/Audio/ 下以固定種子程序合成的佔位音檔（房間底噪、水流、過濾器、氣泡、餵食、換水、刷玻璃、加藥、按鈕），
    /// 循環音的頭尾平滑接續；Data/Audio/AquariumMixer.mixer（Master 底下 Ambience、Equipment、UI，公開四個音量參數）；
    /// Data/Audio/AquariumAudio.asset 引用上述資產。重跑時覆寫音檔與設定並保留 GUID，混音器已存在且結構正確時保留。
    /// </summary>
    public static class BuildAudio
    {
        internal const string AudioFolder = "Assets/_Project/Art/Audio";
        internal const string DataFolder = "Assets/_Project/Data/Audio";
        internal const string MixerPath = DataFolder + "/AquariumMixer.mixer";
        internal const string ProfilePath = DataFolder + "/AquariumAudio.asset";
        internal static readonly string[] Groups = { "Ambience", "Equipment", "UI" };
        private const int SampleRate = 44100;

        [MenuItem("Aquarium/Setup/Build Audio")]
        public static void Run()
        {
            Directory.CreateDirectory(AudioFolder);
            Directory.CreateDirectory(DataFolder);

            var clips = new (string name, float[] samples)[]
            {
                ("RoomTone", Loopable(RoomTone(8f), 0.5f)),
                ("WaterFlow", Loopable(WaterFlow(6f), 0.5f)),
                ("FilterHum", Loopable(FilterHum(4f), 0.25f)),
                ("Bubbles", Loopable(Bubbles(5f), 0.3f)),
                ("Feed", Feed()),
                ("WaterChange", WaterChange()),
                ("GlassScrub", GlassScrub()),
                ("Dose", Dose()),
                ("UIClick", Click()),
            };
            foreach (var (name, samples) in clips) WriteWav(Path.Combine(AudioFolder, name + ".wav"), samples);
            AssetDatabase.Refresh();

            var mixer = EnsureMixer();
            var profile = AssetDatabase.LoadAssetAtPath<AquariumAudioProfile>(ProfilePath);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<AquariumAudioProfile>();
                AssetDatabase.CreateAsset(profile, ProfilePath);
            }
            var defaults = ScriptableObject.CreateInstance<AquariumAudioProfile>();
            EditorUtility.CopySerialized(defaults, profile);
            UnityEngine.Object.DestroyImmediate(defaults);
            AudioClip Clip(string name) => AssetDatabase.LoadAssetAtPath<AudioClip>($"{AudioFolder}/{name}.wav");
            profile.mixer = mixer;
            profile.ambienceGroup = Group(mixer, "Ambience");
            profile.equipmentGroup = Group(mixer, "Equipment");
            profile.uiGroup = Group(mixer, "UI");
            profile.roomTone = Clip("RoomTone");
            profile.waterFlow = Clip("WaterFlow");
            profile.filterHum = Clip("FilterHum");
            profile.bubbles = Clip("Bubbles");
            profile.feed = Clip("Feed");
            profile.waterChange = Clip("WaterChange");
            profile.glassScrub = Clip("GlassScrub");
            profile.dose = Clip("Dose");
            profile.uiClick = Clip("UIClick");
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();
            Debug.Log($"[AQ-135] 聲景資產已產生：{clips.Length} 個佔位音檔（{AudioFolder}）、混音器 {MixerPath}（Master／{string.Join("／", Groups)}）、{ProfilePath}");
        }

        internal static AudioMixerGroup Group(AudioMixer mixer, string name)
        {
            foreach (var group in mixer.FindMatchingGroups(string.Empty))
                if (group.name == name) return group;
            return null;
        }

        // ---------- 混音器（Unity 沒有公開建立 AudioMixer 的 API，以反射呼叫編輯器內部的 AudioMixerController） ----------

        private static AudioMixer EnsureMixer()
        {
            var existing = AssetDatabase.LoadAssetAtPath<AudioMixer>(MixerPath);
            if (existing != null && IsValid(existing)) return existing;
            if (existing != null) AssetDatabase.DeleteAsset(MixerPath);

            var assembly = typeof(UnityEditor.Editor).Assembly;
            var controllerType = assembly.GetType("UnityEditor.Audio.AudioMixerController");
            var groupType = assembly.GetType("UnityEditor.Audio.AudioMixerGroupController");
            var pathType = assembly.GetType("UnityEditor.Audio.AudioGroupParameterPath");
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
            var controller = controllerType.GetMethod("CreateMixerControllerAtPath", flags).Invoke(null, new object[] { MixerPath });
            var master = controllerType.GetProperty("masterGroup", flags).GetValue(controller);
            var groups = new object[Groups.Length + 1];
            groups[0] = master;
            for (var i = 0; i < Groups.Length; i++)
            {
                var group = controllerType.GetMethod("CreateNewGroup", flags).Invoke(controller, new object[] { Groups[i], false });
                controllerType.GetMethod("AddChildToParent", flags).Invoke(controller, new[] { group, master });
                groups[i + 1] = group;
            }
            // 公開每個群組的音量：MasterVolume、AmbienceVolume、EquipmentVolume、UIVolume。
            var names = new[] { "MasterVolume", "AmbienceVolume", "EquipmentVolume", "UIVolume" };
            for (var i = 0; i < groups.Length; i++)
            {
                var guid = groupType.GetMethod("GetGUIDForVolume", flags).Invoke(groups[i], null);
                var path = Activator.CreateInstance(pathType, groups[i], guid);
                controllerType.GetMethod("AddExposedParameter", flags).Invoke(controller, new[] { path });
                var property = controllerType.GetProperty("exposedParameters", flags);
                var parameters = (Array)property.GetValue(controller);
                for (var p = 0; p < parameters.Length; p++)
                {
                    var parameter = parameters.GetValue(p);
                    var guidField = parameter.GetType().GetField("guid", flags);
                    if (!guidField.GetValue(parameter).Equals(guid)) continue;
                    parameter.GetType().GetField("name", flags).SetValue(parameter, names[i]);
                    parameters.SetValue(parameter, p);
                }
                property.SetValue(controller, parameters);
            }
            EditorUtility.SetDirty((UnityEngine.Object)controller);
            AssetDatabase.SaveAssets();
            return AssetDatabase.LoadAssetAtPath<AudioMixer>(MixerPath);
        }

        /// <summary>混音器有三個子群組且四個音量參數都已公開。</summary>
        internal static bool IsValid(AudioMixer mixer)
        {
            foreach (var name in Groups)
                if (Group(mixer, name) == null) return false;
            foreach (var parameter in new[] { "MasterVolume", "AmbienceVolume", "EquipmentVolume", "UIVolume" })
                if (!mixer.GetFloat(parameter, out _)) return false;
            return true;
        }

        // ---------- 合成（固定種子，重跑結果一致） ----------

        private static float[] RoomTone(float seconds)
        {
            var random = new System.Random(135);
            var samples = new float[(int)(seconds * SampleRate)];
            float brown = 0f, low = 0f;
            for (var i = 0; i < samples.Length; i++)
            {
                brown = brown * 0.998f + Noise(random) * 0.02f;
                low += (brown - low) * 0.05f;
                samples[i] = low * 2.2f;
            }
            return Normalize(samples, 0.25f);
        }

        private static float[] WaterFlow(float seconds)
        {
            var random = new System.Random(136);
            var samples = new float[(int)(seconds * SampleRate)];
            float a = 0f, b = 0f;
            for (var i = 0; i < samples.Length; i++)
            {
                var t = i / (float)SampleRate;
                var n = Noise(random);
                a += (n - a) * 0.12f;
                b += (a - b) * 0.5f;
                // 帶通後的雜訊加上緩慢起伏（整數個週期，循環時接得上）。
                var swell = 0.75f + 0.25f * Mathf.Sin(2f * Mathf.PI * t * 2f / seconds) + 0.1f * Mathf.Sin(2f * Mathf.PI * t * 7f / seconds);
                samples[i] = (a - b) * swell;
            }
            return Normalize(samples, 0.35f);
        }

        private static float[] FilterHum(float seconds)
        {
            var random = new System.Random(137);
            var samples = new float[(int)(seconds * SampleRate)];
            float low = 0f;
            for (var i = 0; i < samples.Length; i++)
            {
                var t = i / (float)SampleRate;
                low += (Noise(random) - low) * 0.08f;
                samples[i] = 0.5f * Mathf.Sin(2f * Mathf.PI * 100f * t) + 0.25f * Mathf.Sin(2f * Mathf.PI * 200f * t) + 0.12f * Mathf.Sin(2f * Mathf.PI * 300f * t) + 0.6f * low;
            }
            return Normalize(samples, 0.3f);
        }

        private static float[] Bubbles(float seconds)
        {
            var random = new System.Random(138);
            var samples = new float[(int)(seconds * SampleRate)];
            var time = 0f;
            while (time < seconds - 0.1f)
            {
                time += 0.02f + (float)random.NextDouble() * 0.09f;
                AddBubble(samples, time, 500f + (float)random.NextDouble() * 900f, 0.4f + (float)random.NextDouble() * 0.6f);
            }
            return Normalize(samples, 0.4f);
        }

        /// <summary>一個氣泡：頻率上揚、快速衰減的正弦波。</summary>
        private static void AddBubble(float[] samples, float start, float frequency, float amplitude)
        {
            var begin = (int)(start * SampleRate);
            var length = (int)(0.05f * SampleRate);
            var phase = 0f;
            for (var i = 0; i < length && begin + i < samples.Length; i++)
            {
                var t = i / (float)SampleRate;
                phase += 2f * Mathf.PI * frequency * (1f + 12f * t) / SampleRate;
                samples[begin + i] += amplitude * Mathf.Sin(phase) * Mathf.Exp(-t * 70f);
            }
        }

        private static float[] Feed()
        {
            var random = new System.Random(139);
            var samples = new float[(int)(1.2f * SampleRate)];
            for (var k = 0; k < 40; k++)
            {
                var start = (float)random.NextDouble() * 0.9f;
                var begin = (int)(start * SampleRate);
                var length = (int)(0.012f * SampleRate);
                for (var i = 0; i < length && begin + i < samples.Length; i++)
                    samples[begin + i] += Noise(random) * Mathf.Exp(-i / (0.002f * SampleRate)) * 0.6f;
            }
            return Normalize(samples, 0.5f);
        }

        private static float[] WaterChange()
        {
            var random = new System.Random(140);
            var samples = new float[(int)(2.5f * SampleRate)];
            float a = 0f, b = 0f;
            for (var i = 0; i < samples.Length; i++)
            {
                var t = i / (float)samples.Length;
                a += (Noise(random) - a) * 0.25f;
                b += (a - b) * 0.05f;
                var envelope = Mathf.SmoothStep(0f, 1f, t * 6f) * Mathf.SmoothStep(1f, 0f, (t - 0.7f) / 0.3f);
                samples[i] = (a - b) * envelope;
            }
            for (var k = 0; k < 30; k++) AddBubble(samples, 0.2f + (float)random.NextDouble() * 1.8f, 300f + (float)random.NextDouble() * 500f, 0.3f);
            return Normalize(samples, 0.5f);
        }

        private static float[] GlassScrub()
        {
            var random = new System.Random(141);
            var samples = new float[(int)(1.2f * SampleRate)];
            float a = 0f, b = 0f;
            for (var i = 0; i < samples.Length; i++)
            {
                var t = i / (float)SampleRate;
                a += (Noise(random) - a) * 0.6f;
                b += (a - b) * 0.2f;
                // 三下來回刷的起伏。
                var stroke = Mathf.Pow(Mathf.Abs(Mathf.Sin(Mathf.PI * t / 0.4f)), 1.5f);
                samples[i] = (a - b) * stroke * (1f - t / 1.2f * 0.3f);
            }
            return Normalize(samples, 0.45f);
        }

        private static float[] Dose()
        {
            var random = new System.Random(142);
            var samples = new float[(int)(0.8f * SampleRate)];
            for (var k = 0; k < 8; k++) AddBubble(samples, 0.05f + k * 0.07f + (float)random.NextDouble() * 0.03f, 350f + (float)random.NextDouble() * 300f, 0.6f);
            return Normalize(samples, 0.45f);
        }

        private static float[] Click()
        {
            var samples = new float[(int)(0.06f * SampleRate)];
            for (var i = 0; i < samples.Length; i++)
            {
                var t = i / (float)SampleRate;
                samples[i] = Mathf.Sin(2f * Mathf.PI * 1800f * t) * Mathf.Exp(-t * 90f);
            }
            return Normalize(samples, 0.5f);
        }

        private static float Noise(System.Random random) => (float)random.NextDouble() * 2f - 1f;

        private static float[] Normalize(float[] samples, float peak)
        {
            var max = 1e-6f;
            foreach (var s in samples) max = Mathf.Max(max, Mathf.Abs(s));
            for (var i = 0; i < samples.Length; i++) samples[i] *= peak / max;
            return samples;
        }

        /// <summary>把結尾的 overlap 秒交叉淡入開頭，循環播放時頭尾接得上。</summary>
        private static float[] Loopable(float[] samples, float overlapSeconds)
        {
            var overlap = Mathf.Min((int)(overlapSeconds * SampleRate), samples.Length / 2);
            var length = samples.Length - overlap;
            var result = new float[length];
            Array.Copy(samples, result, length);
            for (var i = 0; i < overlap; i++)
            {
                var w = (i + 0.5f) / overlap;
                result[i] = samples[i] * w + samples[length + i] * (1f - w);
            }
            return result;
        }

        private static void WriteWav(string path, float[] samples)
        {
            using var stream = new FileStream(path, FileMode.Create);
            using var writer = new BinaryWriter(stream);
            var dataLength = samples.Length * 2;
            writer.Write(new[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F' });
            writer.Write(36 + dataLength);
            writer.Write(new[] { (byte)'W', (byte)'A', (byte)'V', (byte)'E', (byte)'f', (byte)'m', (byte)'t', (byte)' ' });
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write(SampleRate);
            writer.Write(SampleRate * 2);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write(new[] { (byte)'d', (byte)'a', (byte)'t', (byte)'a' });
            writer.Write(dataLength);
            foreach (var s in samples) writer.Write((short)Mathf.RoundToInt(Mathf.Clamp(s, -1f, 1f) * 32767f));
        }
    }
}
