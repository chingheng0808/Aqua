using System;
using System.Collections;
using System.IO;
using Aquarium.Shop;
using UnityEngine;

namespace Aquarium.Wallpaper
{
    /// <summary>明確 CLI 才執行的 Player 匯出驗證，禁止載入／寫入遊戲存檔或啟動背景。</summary>
    public sealed class WallpaperDiagnostics : MonoBehaviour
    {
        public static string Output
        {
            get
            {
                var arguments = Environment.GetCommandLineArgs();
                var index = Array.IndexOf(arguments, "--wallpaper-validate");
                return index >= 0 && index + 1 < arguments.Length ? arguments[index + 1] : null;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSplashScreen)]
        private static void Prepare()
        {
            if (Output == null) return;
            Application.SetStackTraceLogType(LogType.Warning, StackTraceLogType.Full);
            Application.runInBackground = true;
            AudioListener.pause = true;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Initialize()
        {
            if (Output == null) return;
            // CLI 驗證未取得焦點時仍須完成一次匯出；不改一般玩家模式的背景執行設定。
            Application.runInBackground = true;
            foreach (var save in FindObjectsByType<GameSave>())
            {
                save.SavingSuspended = true;
                save.enabled = false;
            }
            var owner = new GameObject("WallpaperPlayerDiagnostics");
            owner.AddComponent<WallpaperDiagnostics>();
        }

        private IEnumerator Start()
        {
            yield return new WaitForSecondsRealtime(.3f);
            try
            {
                if (!Path.IsPathRooted(Output)) throw new ArgumentException("驗證輸出必須是絕對路徑");
                var root = new UnityEngine.UIElements.VisualElement();
                UI.RuntimeFont.Apply(root);
                var font = root.style.unityFontDefinition.value.fontAsset;
                string missing;
                if (font == null || !font.TryAddCharacters("水族箱桌面背景設定餵食換魚水草音量暫停恢復敲擊", out missing))
                    throw new InvalidOperationException("Player 繁體中文字型驗證失敗");
                foreach (var profile in Resources.FindObjectsOfTypeAll<UnityEngine.Rendering.VolumeProfile>())
                    foreach (var component in profile.components)
                        if (component == null) throw new InvalidOperationException("VolumeProfile 有遺失元件：" + profile.name);
                WallpaperSceneExport.Export(Output);
                File.WriteAllText(Path.Combine(Output, "player-validation.txt"), "PASS: Player 匯出成功；GameSave 已停用，未啟動 helper。\n");
                File.WriteAllText(Path.Combine(Output, "font-validation.txt"), "PASS: " + font.faceInfo.familyName + " / " + font.faceInfo.styleName + "\n");
                Debug.Log("[Wallpaper] Player export validation PASS");
                Application.Quit(0);
            }
            catch (Exception exception) { Debug.LogException(exception); Application.Quit(1); }
        }
    }
}
