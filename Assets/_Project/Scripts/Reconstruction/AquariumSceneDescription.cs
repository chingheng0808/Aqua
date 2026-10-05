using System;
using System.Collections.Generic;
using UnityEngine;

namespace Aquarium.Reconstruction
{
    /// <summary>
    /// 可直接套用的魚缸場景描述（AQ-156，schemaVersion 1）：由確認後的照片辨識草稿在本機轉換而成，也用於存檔與分享造景。
    /// Unity 匯入器只負責驗證與建構，不再推論；相同的描述（含 seed）一定產生相同結果。
    ///
    /// 座標是缸內正規化座標（0..1）：原點在缸內左、下、前角，x 向右、y 向上、z 向後，匯入時依 tank.innerSizeM 換算成公尺。
    /// 欄位名稱標示單位（M、Deg），JSON 欄位名稱與型別見 <see cref="SceneDescriptionJson"/>。
    /// </summary>
    public sealed class AquariumSceneDescription
    {
        /// <summary>目前的格式版本；舊版由 <see cref="SceneDescriptionUpgrader"/> 逐版升級。</summary>
        public const int CurrentSchemaVersion = 1;
        public const string NormalizedCoordinateSystem = "tank-normalized-left-bottom-front";
        public const string MatureState = "mature";

        public int schemaVersion = CurrentSchemaVersion;
        public string sceneId = string.Empty;
        public int seed;
        public string coordinateSystem = NormalizedCoordinateSystem;
        public TankInfo tank = new TankInfo();
        public SubstrateInfo substrate = new SubstrateInfo();
        public LightingInfo lighting = new LightingInfo();
        public WaterInfo water = new WaterInfo();
        public SimulationInfo simulation = new SimulationInfo();
        public List<FishGroup> fish = new List<FishGroup>();
        public List<HardscapeItem> hardscape = new List<HardscapeItem>();
        public List<PlantItem> plants = new List<PlantItem>();

        public sealed class TankInfo
        {
            /// <summary>缸體內部尺寸（公尺）。</summary>
            public Vector3 innerSizeM = new Vector3(0.9f, 0.45f, 0.45f);
            /// <summary>水位（缸內高度的比例）。</summary>
            public float waterLevel01 = 0.92f;
        }

        public sealed class SubstrateInfo
        {
            public string catalogId = string.Empty;
            /// <summary>底床在前、後玻璃處的厚度（公尺），沿 z 線性內插。</summary>
            public float frontDepthM = 0.03f;
            public float backDepthM = 0.08f;
        }

        public sealed class LightingInfo
        {
            public float colorTempK = 7000f;
            public float intensity01 = 0.75f;
        }

        public sealed class WaterInfo
        {
            public float tannin01;
            public float turbidity01;
        }

        public sealed class SimulationInfo
        {
            public string initialState = MatureState;
        }

        public sealed class FishGroup
        {
            public string catalogId = string.Empty;
            public int count = 1;
            /// <summary>活動區域（正規化座標的中心與大小），起始位置在其中以 seed 決定。</summary>
            public Vector3 spawnCenter01 = new Vector3(0.5f, 0.5f, 0.5f);
            public Vector3 spawnSize01 = new Vector3(0.8f, 0.5f, 0.8f);
        }

        public sealed class HardscapeItem
        {
            /// <summary>場景內唯一的識別碼（≥ 1），水草的 hostId 以此指定宿主。</summary>
            public int id;
            public string catalogId = string.Empty;
            /// <summary>之後的專屬生成模型（9-7）；MVP 一律使用目錄素材，非空時列為資訊。</summary>
            public string generatedAssetId;
            /// <summary>底部中心的正規化座標；y 由建構時貼合底床。</summary>
            public Vector3 position01;
            public Vector3 rotationDeg;
            /// <summary>相對於目錄素材實際尺寸（HardscapeProfile.NominalSizeM）的倍率。</summary>
            public float sizeScale = 1f;
        }

        public sealed class PlantItem
        {
            public string catalogId = string.Empty;
            public int variant;
            public Vector3 position01;
            public float yawDeg;
            public float scale = 1f;
            /// <summary>附生的宿主（hardscape 的 id）；沒有宿主時為 null。</summary>
            public int? hostId;
        }

        /// <summary>造景物使用的素材變體：由 seed 與 id 決定，驗證與建構使用同一個結果。</summary>
        public int HardscapeVariantIndex(HardscapeItem item, int variantCount)
        {
            if (variantCount <= 1) return 0;
            unchecked
            {
                var hash = (uint)seed * 2654435761u ^ (uint)item.id * 2246822519u;
                hash ^= hash >> 15;
                hash *= 2246822519u;
                hash ^= hash >> 13;
                return (int)(hash % (uint)variantCount);
            }
        }

        /// <summary>依 seed 產生確定性的亂數（建構與轉換共用）。</summary>
        public System.Random CreateRandom(int salt) => new System.Random(unchecked(seed * 486187739 + salt));

        public override string ToString() => $"場景描述 {sceneId}（v{schemaVersion}，魚 {fish.Count} 群、造景 {hardscape.Count}、水草 {plants.Count}）";
    }
}
