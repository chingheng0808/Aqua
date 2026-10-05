using System;
using UnityEngine;

namespace Aquarium.Aquascape
{
    public enum HardscapeKind
    {
        /// <summary>石頭（例：青龍石）。</summary>
        Rock,
        /// <summary>沉木（例：杜鵑根）。</summary>
        Wood,
    }

    /// <summary>網格本地座標中的旋轉盒，作為魚的避障代理（AQ-63）。</summary>
    [Serializable]
    public struct HardscapeObstacleBox
    {
        public Vector3 center;
        public Quaternion rotation;
        public Vector3 halfSize;
    }

    /// <summary>
    /// 一種造景物（石頭、沉木）的資料（AQ-63）：網格、材質、放置規則與避障代理。
    /// 網格原點在底部中心（放置時對齊接觸點），+Y 朝上，單位公尺。
    /// 目前的網格由程式產生（佔位模型），之後換成正式模型時只需替換網格與避障盒。
    /// </summary>
    [CreateAssetMenu(fileName = "HardscapeProfile", menuName = "Aquarium/Hardscape Profile")]
    public sealed class HardscapeProfile : ScriptableObject
    {
        [SerializeField] private string displayName = "造景物";
        [SerializeField] private HardscapeKind kind = HardscapeKind.Rock;
        [SerializeField] private Mesh mesh;
        [SerializeField] private Material material;

        [Header("照片重建的辨識資料（AQ-154；同一種材料的變體共用 catalogId）")]
        [SerializeField] private Aquarium.Recognition.RecognitionInfo recognition;

        [Header("放置")]
        [Tooltip("放置時埋進底砂的比例（佔網格高度），真實造景的石頭與沉木都會埋一部分")]
        [Range(0f, 0.6f)] [SerializeField] private float buryFraction = 0.15f;
        [Tooltip("素材的實際尺寸（公尺，未縮放的網格包圍盒），由 Build Aquascape Assets 寫入；照片重建的 sizeScale 以此為基準（AQ-157）")]
        [SerializeField] private Vector3 nominalSizeM;
        [Tooltip("等比縮放的允許範圍")]
        [SerializeField] private Vector2 scaleRange = new Vector2(0.5f, 2f);
        [Tooltip("最大傾斜角（度）")]
        [Range(0f, 60f)] [SerializeField] private float maxTilt = 35f;

        [Header("避障")]
        [Tooltip("網格本地座標的旋轉盒；石頭一個，沉木每個枝段一個")]
        [SerializeField] private HardscapeObstacleBox[] obstacleBoxes = new HardscapeObstacleBox[0];

        public string DisplayName => displayName;
        /// <summary>照片重建的辨識資料（AQ-154）。</summary>
        public Aquarium.Recognition.RecognitionInfo Recognition => recognition;
        public HardscapeKind Kind => kind;
        public Mesh Mesh => mesh;
        /// <summary>
        /// 素材的實際尺寸（公尺，未縮放的網格包圍盒）。照片重建的 sizeScale 是相對於這個尺寸的倍率（AQ-156、AQ-157）。
        /// 由 Build Aquascape Assets 寫入；舊資產沒有這個值時以網格包圍盒計算。
        /// </summary>
        public Vector3 NominalSizeM => nominalSizeM.sqrMagnitude > 0f ? nominalSizeM : mesh != null ? mesh.bounds.size : Vector3.one * 0.1f;
        public Material Material => material;
        public float BuryFraction => buryFraction;
        public Vector2 ScaleRange => scaleRange;
        public float MaxTilt => maxTilt;
        public HardscapeObstacleBox[] ObstacleBoxes => obstacleBoxes;
    }
}
