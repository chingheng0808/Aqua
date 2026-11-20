using UnityEngine;

namespace Aquarium.Fish
{
    /// <summary>新魚只需標記模型部位並指定此匯入設定，不需撰寫專屬動畫程式。</summary>
    [CreateAssetMenu(fileName = "FishMotionBinding", menuName = "Aquarium/Fish Motion Binding")]
    public sealed class FishMotionBinding : ScriptableObject
    {
        public TextAsset motionData;
        public Mesh targetMesh;
        public Material targetMaterial;
        public FishProfile fishProfile;
        [Tooltip("留空使用一般魚預設；長鰭魚可改用 LongFins 或複製設定微調。")]
        public FishAnimationProfile animationProfile;
    }
}
