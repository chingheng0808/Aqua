using System;
using System.Collections.Generic;
using Aquarium.Fish;
using Aquarium.Plants;
using UnityEngine;

namespace Aquarium.Aquascape
{
    /// <summary>
    /// 造景存檔的資料格式（AQ-72）。以 JsonUtility 讀寫：舊檔缺少的欄位會用預設值，新增欄位不會破壞舊檔，
    /// 階段 8 的多存檔槽由檔名區分（<see cref="AquascapeSave.PathFor"/>），擁有的商品等資料之後直接加欄位並提高版本號。
    ///
    /// Profile 以資產名稱識別（由 Build Aquascape Assets／Build Plant Species 產生，名稱固定）；
    /// 水草數量多，物種另存一張表，每株只記索引。
    /// </summary>
    [Serializable]
    public sealed class AquascapeLayout
    {
        /// <summary>2：造景物識別碼與附生水草（AQ-75）。版本 1 的存檔照常讀取（沒有附生水草）。</summary>
        public const int CurrentVersion = 2;

        public int version = CurrentVersion;
        public string savedAt;
        public List<HardscapeEntry> hardscape = new List<HardscapeEntry>();
        public List<string> plantSpecies = new List<string>();
        public List<PlantEntry> plants = new List<PlantEntry>();

        [Serializable]
        public struct HardscapeEntry
        {
            public string profile;
            public HardscapePose pose;
            /// <summary>造景物識別碼（版本 2）；附生水草以此找附著對象。</summary>
            public int id;
        }

        [Serializable]
        public struct PlantEntry
        {
            /// <summary><see cref="plantSpecies"/> 的索引。</summary>
            public int species;
            public int variant;
            public Vector3 position;
            public float yaw;
            public float scale;
            public float tint;
            /// <summary>附著的造景物識別碼（版本 2）；0 = 種在底砂上。</summary>
            public int host;
            public Vector3 localPosition;
            public Vector3 localNormal;
            /// <summary>還沒長完的比例（AQ-131）；舊存檔沒有這個欄位時為 0，也就是成株。</summary>
            public float immaturity;
        }

        /// <summary>擷取目前的造景：hardscapeRoot 底下的造景物（不含擺放預覽）與 PlantField 的所有水草。</summary>
        public static AquascapeLayout Capture(Transform hardscapeRoot, PlantField field)
        {
            var layout = new AquascapeLayout { savedAt = DateTime.UtcNow.ToString("o") };
            if (hardscapeRoot != null)
            {
                foreach (Transform child in hardscapeRoot)
                {
                    var item = child.GetComponent<HardscapeObject>();
                    if (item == null || item.Profile == null || !child.gameObject.activeSelf) continue;
                    layout.hardscape.Add(new HardscapeEntry { profile = item.Profile.name, pose = item.Pose, id = item.Id });
                }
            }
            if (field != null)
            {
                var remap = new int[field.Species.Count];
                // 只列出缸中有水草的物種：PlantField 清空後物種表仍保留，存檔內容才不會隨操作歷史而不同（AQ-159）。
                var used = new bool[remap.Length];
                for (var i = 0; i < field.Count; i++)
                {
                    var species = field[i].species;
                    if (species >= 0 && species < used.Length) used[species] = true;
                }
                for (var i = 0; i < remap.Length; i++)
                {
                    var profile = field.Species[i];
                    remap[i] = profile != null && used[i] ? layout.plantSpecies.Count : -1;
                    if (profile != null && used[i]) layout.plantSpecies.Add(profile.name);
                }
                for (var i = 0; i < field.Count; i++)
                {
                    var plant = field[i];
                    if (plant.species < 0 || plant.species >= remap.Length || remap[plant.species] < 0) continue;
                    layout.plants.Add(new PlantEntry
                    {
                        species = remap[plant.species],
                        variant = plant.variant,
                        position = plant.position,
                        yaw = plant.yaw,
                        scale = plant.scale,
                        tint = plant.tint,
                        host = plant.host,
                        localPosition = plant.localPosition,
                        localNormal = plant.localNormal,
                        immaturity = plant.immaturity,
                    });
                }
            }
            return layout;
        }

        /// <summary>
        /// 以存檔取代目前的造景：刪除 hardscapeRoot 底下的造景物與所有水草後重建。
        /// 找不到的 Profile 略過並記一次 Warning，回傳略過的項目數。
        /// </summary>
        public int Apply(AquascapeCatalog catalog, FishSchool school, Transform hardscapeRoot, PlantField field)
        {
            var hardscapeProfiles = new Dictionary<string, HardscapeProfile>();
            var plantProfiles = new Dictionary<string, PlantProfile>();
            if (catalog != null)
            {
                foreach (var profile in catalog.Hardscape) if (profile != null) hardscapeProfiles[profile.name] = profile;
                foreach (var profile in catalog.Plants) if (profile != null) plantProfiles[profile.name] = profile;
            }
            if (field != null)
                foreach (var profile in field.Species) if (profile != null && !plantProfiles.ContainsKey(profile.name)) plantProfiles[profile.name] = profile;

            var missing = new HashSet<string>();
            var skipped = 0;
            // 存檔中的識別碼 → 重建的造景物（識別碼重複時會被改成新值，附生水草依這張表對應）。
            var hosts = new Dictionary<int, HardscapeObject>();
            if (hardscapeRoot != null)
            {
                for (var i = hardscapeRoot.childCount - 1; i >= 0; i--)
                {
                    var child = hardscapeRoot.GetChild(i).gameObject;
                    if (child.GetComponent<HardscapeObject>() == null) continue;
                    // 先停用：立刻從 Active、魚的障礙物與流場衰減體中移除，Destroy 延到幀尾也不影響。
                    child.SetActive(false);
                    if (Application.isPlaying) UnityEngine.Object.Destroy(child); else UnityEngine.Object.DestroyImmediate(child);
                }
                foreach (var entry in hardscape)
                {
                    if (entry.profile == null || !hardscapeProfiles.TryGetValue(entry.profile, out var profile))
                    {
                        skipped++;
                        if (missing.Add(entry.profile ?? string.Empty)) Debug.LogWarning($"[AQ-72] 造景存檔：找不到造景物 Profile「{entry.profile}」，略過。");
                        continue;
                    }
                    var item = HardscapeObject.Create(profile, school, hardscapeRoot, entry.id);
                    item.Apply(entry.pose);
                    hosts[entry.id] = item;
                }
                Physics.SyncTransforms();
            }

            if (field != null)
            {
                field.Clear();
                var species = new PlantProfile[plantSpecies.Count];
                for (var i = 0; i < species.Length; i++)
                {
                    if (plantSpecies[i] != null && plantProfiles.TryGetValue(plantSpecies[i], out var profile)) species[i] = profile;
                    else if (missing.Add(plantSpecies[i] ?? string.Empty)) Debug.LogWarning($"[AQ-72] 造景存檔：找不到水草 Profile「{plantSpecies[i]}」，略過。");
                }
                foreach (var plant in plants)
                {
                    var profile = plant.species >= 0 && plant.species < species.Length ? species[plant.species] : null;
                    if (profile == null) { skipped++; continue; }
                    if (plant.host == 0)
                    {
                        field.SetImmaturity(field.Add(profile, plant.variant, plant.position, plant.yaw, plant.scale, plant.tint), plant.immaturity);
                        continue;
                    }
                    // 附生水草：附著對象不存在（Profile 缺少而略過）時一併略過。
                    if (!hosts.TryGetValue(plant.host, out var host) || host == null) { skipped++; continue; }
                    field.SetImmaturity(field.AddAttached(profile, plant.variant, host.Id, host.transform.localToWorldMatrix,
                        plant.localPosition, plant.localNormal, plant.yaw, plant.scale, plant.tint), plant.immaturity);
                }
            }
            return skipped;
        }
    }
}
