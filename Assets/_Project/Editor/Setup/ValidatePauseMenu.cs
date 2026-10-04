using System;
using Aquarium.Lighting;
using Aquarium.Shop;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using Object = UnityEngine.Object;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// Esc 暫停選單（AQ-142）的驗證：Esc 開啟時暫停日夜週期、再按一次還原；原本就暫停的時間關閉選單後仍暫停；
    /// 有面板開著時 Esc 先關閉面板、不開選單；離開遊戲會關閉選單、還原暫停並呼叫結束（驗證中替換成記錄）；
    /// Viewing/Pause 綁定 Esc，攝影、造景、商店原本的 Esc 綁定不變。不動到場景、資產與玩家的存檔。
    /// </summary>
    public static class ValidatePauseMenu
    {
        [MenuItem("Aquarium/Validation/Validate Pause Menu")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[Aquarium] 請先停止 Play 再執行暫停選單驗證。");
                return;
            }
            // 日夜週期與面板放在停用的物件上：只測暫停與開關邏輯，不觸發它們在編輯模式的 OnEnable。
            var root = new GameObject("__AQ142Validation") { hideFlags = HideFlags.HideAndDontSave };
            root.SetActive(false);
            var originalQuit = PauseMenuUI.QuitAction;
            try
            {
                var dayCycle = root.AddComponent<AquariumDayCycle>();
                var maintenance = root.AddComponent<MaintenanceUI>();
                var menu = root.AddComponent<PauseMenuUI>();
                menu.Configure(null, dayCycle, null, null);
                var quits = 0;
                PauseMenuUI.QuitAction = () => quits++;

                // 1. Esc 開關與暫停。
                dayCycle.Paused = false;
                Require(menu.HandleEscape() && menu.IsOpen && dayCycle.Paused, "Esc 應開啟選單並暫停時間");
                Require(!menu.HandleEscape() && !menu.IsOpen && !dayCycle.Paused, "再按 Esc 應關閉選單並恢復時間");
                dayCycle.Paused = true;
                menu.SetOpen(true);
                menu.SetOpen(false);
                Require(dayCycle.Paused, "原本就暫停的時間，關閉選單後應維持暫停");
                dayCycle.Paused = false;

                // 2. 有面板開著時先關閉面板。
                maintenance.SetOpen(true);
                Require(!menu.HandleEscape() && !maintenance.IsOpen && !menu.IsOpen && !dayCycle.Paused, "有面板開著時 Esc 應先關閉面板、不開選單");
                Require(menu.HandleEscape() && menu.IsOpen, "面板都關閉後 Esc 應開啟選單");

                // 3. 離開遊戲。
                menu.Quit();
                Require(quits == 1 && !menu.IsOpen && !dayCycle.Paused, "離開遊戲應關閉選單、還原暫停並結束一次");

                // 4. 輸入綁定。
                var input = AssetDatabase.LoadAssetAtPath<InputActionAsset>(BuildAquascapeAssets.InputActionsPath);
                bool BoundToEscape(string action)
                {
                    var found = input.FindAction(action);
                    if (found == null) return false;
                    foreach (var binding in found.bindings) if (binding.path == "<Keyboard>/escape") return true;
                    return false;
                }
                Require(BoundToEscape("Viewing/Pause"), "Viewing/Pause 應綁定 Esc");
                Require(BoundToEscape("Photo/Exit") && BoundToEscape("Aquascape/Cancel") && BoundToEscape("Shop/Cancel"), "攝影、造景、商店原本的 Esc 綁定應保留");

                Debug.Log("[AQ-142] 暫停選單驗證通過：Esc 開啟選單並暫停時間、再按一次恢復；原本就暫停的時間關閉選單後維持暫停；" +
                          "有面板開著時 Esc 先關閉面板；離開遊戲關閉選單、還原暫停並結束一次；Viewing/Pause 綁定 Esc，攝影、造景、商店的 Esc 綁定保留");
            }
            catch (Exception exception)
            {
                Debug.LogError(exception.Message);
            }
            finally
            {
                PauseMenuUI.QuitAction = originalQuit;
                Object.DestroyImmediate(root);
            }
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-142] " + message);
        }
    }
}
