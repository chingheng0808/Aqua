using System;
using Aquarium.Audio;
using Aquarium.Settings;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 聲景與音量設定（AQ-135）的驗證：素材齊全、循環音頭尾接得上；混音器有 Ambience／Equipment／UI 群組並公開四個音量；
    /// 音量轉 dB；設定存進 PlayerPrefs 後由另一個元件讀回一致（用驗證專用的前綴，不影響玩家的設定）；
    /// 設備安裝與移除時設備聲平滑淡入淡出（不瞬間跳變），長時間推進不會多建 AudioSource；維護動作與按鈕播放對應的一次性音效。
    /// </summary>
    public static class ValidateAudioSettings
    {
        private const string Prefix = "Aquarium.Validation.Audio.";

        [MenuItem("Aquarium/Validation/Validate Audio Settings")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[Aquarium] 請先停止 Play 再執行音量設定驗證。");
                return;
            }
            GameObject root = null;
            PlayerAudioSettings writer = null;
            try
            {
                var profile = AssetDatabase.LoadAssetAtPath<AquariumAudioProfile>(BuildAudio.ProfilePath);
                Require(profile != null && profile.mixer != null, "請先執行 Build Audio");
                var clips = new[] { profile.roomTone, profile.waterFlow, profile.filterHum, profile.bubbles, profile.feed, profile.waterChange, profile.glassScrub, profile.dose, profile.uiClick };
                foreach (var clip in clips) Require(clip != null && clip.length > 0.02f, "聲景素材不齊全，請重新執行 Build Audio");

                // 1. 循環音頭尾接得上：最後一個樣本與第一個樣本相近。
                var worstSeam = 0f;
                foreach (var clip in new[] { profile.roomTone, profile.waterFlow, profile.filterHum, profile.bubbles })
                {
                    var data = new float[clip.samples * clip.channels];
                    Require(clip.GetData(data, 0), $"讀不到 {clip.name} 的樣本");
                    var seam = Mathf.Abs(data[data.Length - 1] - data[0]);
                    worstSeam = Mathf.Max(worstSeam, seam);
                    Require(seam < 0.05f, $"{clip.name} 循環時頭尾不連續（差 {seam:F3}）");
                }

                // 2. 混音器群組與公開參數。
                foreach (var name in BuildAudio.Groups) Require(BuildAudio.Group(profile.mixer, name) != null, $"混音器缺少 {name} 群組");
                for (var i = 0; i < 4; i++)
                    Require(profile.mixer.GetFloat(PlayerAudioSettings.ParameterName((AudioChannel)i), out _), $"混音器沒有公開 {PlayerAudioSettings.ParameterName((AudioChannel)i)}");
                Require(profile.ambienceGroup != null && profile.equipmentGroup != null && profile.uiGroup != null, "聲景設定沒有指定混音器群組");

                // 3. dB 轉換。
                Require(Mathf.Approximately(PlayerAudioSettings.ToDecibels(1f), 0f) && Mathf.Abs(PlayerAudioSettings.ToDecibels(0.5f) + 6.02f) < 0.01f &&
                        PlayerAudioSettings.ToDecibels(0f) == PlayerAudioSettings.MinDecibels, "音量轉 dB 不正確");

                // 4. 設定存讀（驗證專用前綴）。
                root = new GameObject("__AQ135Validation") { hideFlags = HideFlags.HideAndDontSave };
                writer = root.AddComponent<PlayerAudioSettings>();
                writer.Configure(null, Prefix);
                writer.DeleteSaved();
                writer.Load();
                Require(writer.Volume(AudioChannel.Master) == 1f && !writer.Muted, "沒有存過時應為全音量、不靜音");
                writer.SetVolume(AudioChannel.Master, 0.8f);
                writer.SetVolume(AudioChannel.Ambience, 0.25f);
                writer.SetVolume(AudioChannel.Equipment, 0f);
                writer.SetVolume(AudioChannel.UI, 1.7f);
                writer.SetMuted(true);
                var reader = new GameObject("Reader").AddComponent<PlayerAudioSettings>();
                reader.transform.SetParent(root.transform, false);
                reader.Configure(null, Prefix);
                reader.Load();
                Require(Mathf.Approximately(reader.Volume(AudioChannel.Master), 0.8f) && Mathf.Approximately(reader.Volume(AudioChannel.Ambience), 0.25f) &&
                        reader.Volume(AudioChannel.Equipment) == 0f && reader.Volume(AudioChannel.UI) == 1f && reader.Muted, "讀回的音量設定不一致（超過範圍應夾在 0～1）");

                // 5. 聲景：設備聲淡入淡出、音源數量固定。
                var scape = new GameObject("Soundscape").AddComponent<AquariumSoundscape>();
                scape.transform.SetParent(root.transform, false);
                scape.Configure(profile, null, null, null, null, null);
                scape.OverrideEquipment(0, false);
                scape.Bind();
                var sources = scape.SourceCount;
                Require(sources == 6, $"應建立 6 個音源（實際 {sources}）");
                const float step = 1f / 60f;
                for (var i = 0; i < 300; i++) scape.Tick(step);
                Require(scape.LoopVolume(2) == 0f && scape.LoopVolume(3) == 0f && Mathf.Approximately(scape.LoopVolume(1), profile.waterFlowVolume * profile.stillWaterFactor),
                    "沒有設備時不應有設備聲、水流聲應較小");
                scape.OverrideEquipment(1, true);
                scape.Tick(step);
                var afterOneFrame = scape.LoopVolume(2);
                Require(afterOneFrame > 0f && afterOneFrame < profile.filterVolume[0] * 0.2f, "安裝過濾器後聲音應平滑淡入，不應瞬間跳到目標音量");
                var fadeFrames = 1;
                while (scape.LoopVolume(2) < profile.filterVolume[0] && fadeFrames < 1000) { scape.Tick(step); fadeFrames++; }
                Require(Mathf.Approximately(scape.LoopVolume(3), profile.bubblesVolume), "打氣石的聲音應淡入到目標音量");
                scape.OverrideEquipment(2, false);
                for (var i = 0; i < 600; i++) scape.Tick(step);
                Require(Mathf.Approximately(scape.LoopVolume(2), profile.filterVolume[1]) && scape.LoopVolume(3) == 0f, "升級過濾器、移除打氣石後音量不正確");
                Require(scape.SourceCount == sources, "長時間推進不應多建音源");
                scape.Bind();
                Require(scape.SourceCount == sources, "重複 Bind 不應多建音源");

                // 6. 一次性音效。
                var onAction = typeof(AquariumSoundscape).GetMethod("OnActionApplied", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                onAction.Invoke(scape, new object[] { "feed" });
                Require(scape.LastOneShot == profile.feed, "餵食應播放餵食音效");
                onAction.Invoke(scape, new object[] { "water" });
                Require(scape.LastOneShot == profile.waterChange, "換水應播放換水音效");
                onAction.Invoke(scape, new object[] { "glass" });
                Require(scape.LastOneShot == profile.glassScrub, "刷玻璃應播放刷玻璃音效");
                onAction.Invoke(scape, new object[] { "carbon" });
                Require(scape.LastOneShot == profile.dose, "加藥應播放加藥音效");
                scape.PlayClick();
                Require(scape.LastOneShot == profile.uiClick, "按鈕應播放點擊音");

                Debug.Log($"[AQ-135] 音量設定驗證通過：9 個素材、循環頭尾最大差 {worstSeam:F3}；混音器 Master／Ambience／Equipment／UI 與四個公開音量；50% = −6.02 dB、0 = −80 dB；" +
                          $"音量與靜音存進 PlayerPrefs 後讀回一致（超出範圍夾住）；設備聲安裝後 {fadeFrames} 幀（{fadeFrames * step:F2} 秒）淡入、升級與移除平滑切換、固定 {sources} 個音源；" +
                          "餵食、換水、刷玻璃、加藥與按鈕各自播放對應音效");
            }
            catch (Exception exception)
            {
                Debug.LogError(exception.Message);
            }
            finally
            {
                if (writer != null) writer.DeleteSaved();
                PlayerPrefs.Save();
                if (root != null) Object.DestroyImmediate(root);
            }
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-135] " + message);
        }
    }
}
