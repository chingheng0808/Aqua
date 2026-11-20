using System.Collections.Generic;
using UnityEngine;

namespace Aquarium.Fish
{
    /// <summary>每組原材質與外觀共用一份材質；最後一條使用的魚釋放時銷毀，不修改原資產。</summary>
    internal static class FishRenderMaterialCache
    {
        internal sealed class Entry
        {
            public Material Source;
            public FishAppearance Appearance;
            public Material Material;
            public int Version = -1;
            public int Users;
        }

        private static readonly Dictionary<(Material, FishAppearance), Entry> entries = new Dictionary<(Material, FishAppearance), Entry>();
        private static readonly HashSet<FishMotor> owners = new HashSet<FishMotor>();
#if UNITY_EDITOR
        private static readonly List<FishMotor> destroyedOwners = new List<FishMotor>();
#endif

        internal static Entry Acquire(Material source, FishAppearance appearance, FishMotor owner)
        {
            var key = (source, appearance);
            if (!entries.TryGetValue(key, out var entry))
            {
                entry = new Entry { Source = source, Appearance = appearance };
                entries.Add(key, entry);
            }
            entry.Users++;
            owners.Add(owner);
            Refresh(entry);
            return entry;
        }

        internal static void Refresh(Entry entry)
        {
            if (entry.Material != null && entry.Version == entry.Appearance.Version) return;
            if (entry.Material == null)
                entry.Material = new Material(entry.Source)
                {
                    name = entry.Source.name + " (Fish Appearance)",
                    hideFlags = HideFlags.HideAndDontSave,
                    enableInstancing = true,
                };
            // 先還原來源，外觀移除貼圖時才不會留下上個版本的覆寫。
            entry.Material.CopyPropertiesFromMaterial(entry.Source);
            entry.Material.enableInstancing = true;
            entry.Appearance.ApplyTo(entry.Material);
            entry.Version = entry.Appearance.Version;
        }

        internal static void Release(Entry entry, FishMotor owner)
        {
            owners.Remove(owner);
            if (--entry.Users > 0) return;
            entries.Remove((entry.Source, entry.Appearance));
            Destroy(entry.Material);
            entry.Material = null;
        }

        private static void Destroy(Material material)
        {
            if (material == null) return;
            if (Application.isPlaying) Object.Destroy(material); else Object.DestroyImmediate(material);
        }

        private static void ReleaseAll()
        {
            // 只在離開 Play／重編譯／結束時配置快照，讓還原 Renderer 時可以安全移出 owners。
            var snapshot = new List<FishMotor>(owners);
            foreach (var owner in snapshot)
                if (!ReferenceEquals(owner, null)) owner.ReleaseRenderingMaterial();
            foreach (var entry in entries.Values) Destroy(entry.Material);
            entries.Clear();
            owners.Clear();
        }

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
        private static void HookEditorCleanup()
        {
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload -= ReleaseAll;
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += ReleaseAll;
            UnityEditor.EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            UnityEditor.EditorApplication.playModeStateChanged += OnPlayModeChanged;
            UnityEditor.EditorApplication.hierarchyChanged -= ReleaseDestroyedOwners;
            UnityEditor.EditorApplication.hierarchyChanged += ReleaseDestroyedOwners;
        }

        private static void ReleaseDestroyedOwners()
        {
            // 非 ExecuteAlways 元件在編輯模式刪除時不一定有 OnDestroy；驗證／重建場景也要釋放。
            if (Application.isPlaying || owners.Count == 0) return;
            destroyedOwners.Clear();
            foreach (var owner in owners)
                if (owner == null) destroyedOwners.Add(owner);
            foreach (var owner in destroyedOwners)
                if (!ReferenceEquals(owner, null)) owner.ReleaseRenderingMaterial();
            destroyedOwners.Clear();
        }

        private static void OnPlayModeChanged(UnityEditor.PlayModeStateChange state)
        {
            if (state == UnityEditor.PlayModeStateChange.ExitingPlayMode) ReleaseAll();
        }
#endif

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            ReleaseAll();
            Application.quitting -= ReleaseAll;
            Application.quitting += ReleaseAll;
        }
    }
}
