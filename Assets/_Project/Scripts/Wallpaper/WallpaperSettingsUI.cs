using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Aquarium.Wallpaper
{
    public static class WallpaperSettingsUI
    {
        public static void Build(VisualElement parent)
        {
            if (parent == null) return;
            parent.Q("desktop-wallpaper-settings")?.RemoveFromHierarchy();
            var foldout = new Foldout { name = "desktop-wallpaper-settings", text = "桌面動態背景", value = false };
            foldout.AddToClassList("wallpaper-settings");
            parent.Add(foldout);
            if (!WallpaperController.Supported)
            {
                foldout.Add(Note("桌面背景目前支援 macOS 13 以上版本。Windows 將於未來提供。"));
                return;
            }
            var controller = WallpaperController.Get();
            if (controller == null) return;
            var draft = controller.Settings.Clone();
            var observedSettings = controller.Settings;
            var scroll = new VisualElement();
            foldout.Add(scroll);
            AddToggle(scroll, "啟用桌面背景", draft.enabled, value => draft.enabled = value);
            var screenIds = new List<string>();
            var screen = new DropdownField("顯示螢幕", new List<string> { "主螢幕", "全部螢幕" }, 0);
            void RefreshDisplays()
            {
                var names = new List<string> { "主螢幕", "全部螢幕" };
                screenIds.Clear(); screenIds.Add("main"); screenIds.Add("all");
                for (var i = 0; i < controller.Displays.Length; i++)
                {
                    var display = controller.Displays[i];
                    screenIds.Add(display.id);
                    names.Add($"{i + 1}. {display.name}（{display.width}×{display.height}）");
                }
                if (!screenIds.Contains(draft.screens)) { screenIds.Add(draft.screens); names.Add("先前選取的螢幕（尚未連接）"); }
                screen.choices = names;
                screen.SetValueWithoutNotify(names[screenIds.IndexOf(draft.screens)]);
            }
            RefreshDisplays();
            screen.RegisterValueChangedCallback(evt =>
            {
                var index = screen.choices.IndexOf(evt.newValue);
                if (index >= 0 && index < screenIds.Count) draft.screens = screenIds[index];
            });
            scroll.Add(screen);
            scroll.Add(ActionButton("讀取螢幕清單", controller.ReadDisplays));
            AddChoice(scroll, "畫質", new[] { "低", "中", "高", "自動" }, new[] { "low", "medium", "high", "auto" }, draft.quality, value => draft.quality = value);
            AddChoice(scroll, "FPS 上限", new[] { "15", "24", "30", "60" }, new[] { "15", "24", "30", "60" }, draft.fps.ToString(), value => draft.fps = int.Parse(value));
            var volume = new Slider("環境音量", 0, 1) { value = (float)draft.volume };
            volume.RegisterValueChangedCallback(evt => draft.volume = evt.newValue);
            scroll.Add(volume);
            AddToggle(scroll, "環境音靜音", draft.muted, value => draft.muted = value);
            AddToggle(scroll, "前景全螢幕程式時暫停", draft.pauseFullscreen, value => draft.pauseFullscreen = value);
            AddToggle(scroll, "桌面完全被遮擋時暫停", draft.pauseOccluded, value => draft.pauseOccluded = value);
            AddToggle(scroll, "電池／省電模式降至 15 FPS", draft.reduceOnBattery, value => draft.reduceOnBattery = value);
            AddToggle(scroll, "閒置時降低幀率", draft.reduceWhenIdle, value => draft.reduceWhenIdle = value);
            AddToggle(scroll, "登入時自動啟動", draft.startAtLogin, value => draft.startAtLogin = value);
            var tap = new Toggle("空白桌面單擊敲魚缸") { value = draft.tapEnabled };
            scroll.Add(tap);
            scroll.Add(Note("只觀察左鍵按下／放開的位置，以及有無左鍵拖曳；不讀取拖曳座標、不攔截操作、不讀鍵盤、不記錄或上傳。需要輔助使用權限辨識桌面圖示，未授權時背景仍可使用。"));
            var consent = new VisualElement { style = { display = DisplayStyle.None } };
            consent.Add(Note("是否同意上述桌面點擊觀察？同意後按「套用桌面設定」啟用，可隨時一鍵關閉。"));
            consent.Add(ActionButton("同意並選取敲擊功能", () =>
            {
                draft.tapConsentVersion = 2;
                draft.tapEnabled = true;
                tap.SetValueWithoutNotify(true);
                consent.style.display = DisplayStyle.None;
            }));
            consent.Add(ActionButton("取消", () => { draft.tapEnabled = false; tap.SetValueWithoutNotify(false); consent.style.display = DisplayStyle.None; }));
            scroll.Add(consent);
            tap.RegisterValueChangedCallback(evt =>
            {
                if (evt.newValue && draft.tapConsentVersion != 2)
                {
                    tap.SetValueWithoutNotify(false);
                    consent.style.display = DisplayStyle.Flex;
                    return;
                }
                draft.tapEnabled = evt.newValue;
                consent.style.display = DisplayStyle.None;
            });
            AddToggle(scroll, "敲擊玻璃音效", draft.tapSoundEnabled, value => draft.tapSoundEnabled = value);
            var tapVolume = new Slider("敲擊音量", 0, 1) { value = (float)draft.tapVolume };
            tapVolume.RegisterValueChangedCallback(evt => draft.tapVolume = evt.newValue);
            scroll.Add(tapVolume);
            AddToggle(scroll, "敲擊時附近魚受驚", draft.startleEnabled, value => draft.startleEnabled = value);
            scroll.Add(ActionButton("檢查桌面敲擊權限", controller.CheckTapPermission));
            scroll.Add(ActionButton("立即關閉桌面敲擊", () =>
            {
                draft.tapEnabled = false;
                tap.SetValueWithoutNotify(false);
                consent.style.display = DisplayStyle.None;
                var settings = controller.Settings.Clone();
                settings.tapEnabled = false;
                controller.Apply(settings);
            }));
            var status = new Label(controller.Status);
            status.AddToClassList("wallpaper-status");
            scroll.Add(Note("背景不接收桌面操作；餵食、魚隻與造景仍在主程式調整。鎖定或睡眠時會暫停。"));
            var apply = new Button(() =>
            {
                try { controller.Apply(draft); }
                catch (Exception) { status.text = "設定未套用，請確認選項。"; }
            }) { text = "套用桌面設定" };
            apply.AddToClassList("shop-buy");
            apply.AddToClassList("wallpaper-apply");
            scroll.Add(apply);
            scroll.Add(status);
            void Refresh()
            {
                if (controller.SettingsRejected && !ReferenceEquals(observedSettings, controller.Settings))
                {
                    Build(parent);
                    return;
                }
                observedSettings = controller.Settings;
                RefreshDisplays(); status.text = controller.Status;
            }
            // 設定頁可能被移出再放回畫面：重新放回時補上訂閱並刷新狀態，避免顯示建立當下的舊狀態。
            controller.Changed += Refresh;
            foldout.RegisterCallback<AttachToPanelEvent>(_ =>
            {
                controller.Changed -= Refresh;
                controller.Changed += Refresh;
                Refresh();
            });
            foldout.RegisterCallback<DetachFromPanelEvent>(_ => controller.Changed -= Refresh);
        }

        private static Label Note(string text)
        {
            var note = new Label(text);
            note.AddToClassList("wallpaper-note");
            return note;
        }

        private static Button ActionButton(string text, Action clicked)
        {
            var button = new Button(clicked) { text = text };
            button.AddToClassList("shop-tab");
            button.AddToClassList("wallpaper-button");
            return button;
        }

        private static void AddToggle(VisualElement parent, string label, bool value, Action<bool> changed)
        {
            var toggle = new Toggle(label) { value = value };
            toggle.RegisterValueChangedCallback(evt => changed(evt.newValue));
            parent.Add(toggle);
        }

        private static void AddChoice(VisualElement parent, string label, string[] names, string[] values, string initial, Action<string> changed)
        {
            var choice = new DropdownField(label, new List<string>(names), Mathf.Max(0, Array.IndexOf(values, initial)));
            choice.RegisterValueChangedCallback(evt => changed(values[Array.IndexOf(names, evt.newValue)]));
            parent.Add(choice);
        }
    }
}
