using System;
using Aquarium.CustomFish;
using Aquarium.Fish;
using Aquarium.Shop;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 把 Fish Studio（新增魚種畫面與自訂魚註冊）加入正式遊戲場景；可重複執行，不重建場景、不累積重複元件。
    /// Build Game Scene 也呼叫同一個 Install，重建場景後一樣具備。
    /// </summary>
    public static class AddFishStudio
    {
        public const string LayoutPath = "Assets/_Project/Art/UI/FishStudioUI.uxml";
        private const string SmallTemplatePath = "Assets/_Project/Data/FishProfile_NeonTetra.asset";
        private const string LargeTemplatePath = "Assets/_Project/Data/FishProfile_PearlGourami.asset";

        [MenuItem("Aquarium/Setup/Add Fish Studio to Game Scene")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("請先離開 Play Mode。");
            var scene = SceneManager.GetSceneByPath(BuildGameScene.ScenePath);
            if (scene.IsValid() && scene.isLoaded && scene.isDirty) throw new InvalidOperationException("請先儲存正式遊戲場景。");
            var opened = !scene.IsValid() || !scene.isLoaded;
            if (opened) scene = EditorSceneManager.OpenScene(BuildGameScene.ScenePath, OpenSceneMode.Additive);
            try
            {
                ShopUI shopUI = null;
                foreach (var root in scene.GetRootGameObjects())
                    if (shopUI == null) shopUI = root.GetComponentInChildren<ShopUI>(true);
                if (shopUI == null) throw new InvalidOperationException("遊戲場景找不到 ShopUI。");
                AquariumGame game = null;
                foreach (var root in scene.GetRootGameObjects())
                    if (game == null) game = root.GetComponentInChildren<AquariumGame>(true);
                Install(shopUI.gameObject, shopUI.GetComponent<UIDocument>(), game);
                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("無法儲存遊戲場景。");
            }
            finally
            {
                if (opened) EditorSceneManager.CloseScene(scene, true);
            }
            Debug.Log("[FishStudio] 遊戲場景已加入「新增魚種」與自訂魚註冊；Play 後左上角「新增魚種」開啟。");
        }

        internal static void Install(GameObject shop, UIDocument document, AquariumGame game)
        {
            if (shop == null || document == null || document.panelSettings == null) throw new InvalidOperationException("缺少商店 UIDocument 或 PanelSettings。");
            if (game == null) throw new InvalidOperationException("缺少 AquariumGame。");
            var layout = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(LayoutPath);
            var small = AssetDatabase.LoadAssetAtPath<FishProfile>(SmallTemplatePath);
            var large = AssetDatabase.LoadAssetAtPath<FishProfile>(LargeTemplatePath);
            if (layout == null || small == null || large == null) throw new InvalidOperationException("缺少 FishStudioUI.uxml 或範本物種（霓虹燈、珍珠馬甲）。");
            var registry = shop.GetComponent<CustomFishRegistry>();
            if (registry == null) registry = shop.AddComponent<CustomFishRegistry>();
            registry.Configure(game, small, large);
            var ui = shop.GetComponent<FishStudioUI>();
            if (ui == null) ui = shop.AddComponent<FishStudioUI>();
            // 個人自用工具：把本機專案的服務啟動器路徑寫入場景，建置版的「啟動服務」按鈕直接開啟它。
            var launcher = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "..", "Services", "fishstudio", "Start Fish Studio.command"));
            ui.Configure(layout, document.panelSettings, registry, AssetDatabase.LoadAssetAtPath<InputActionAsset>(BuildAquascapeAssets.InputActionsPath),
                System.IO.File.Exists(launcher) ? launcher : null);
            EditorUtility.SetDirty(registry);
            EditorUtility.SetDirty(ui);
        }
    }
}
