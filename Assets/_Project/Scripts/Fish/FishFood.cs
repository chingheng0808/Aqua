using Unity.Collections;
using Unity.Mathematics;

namespace Aquarium.Fish
{
    /// <summary>
    /// 飼料片（AQ-121）：<see cref="FishSchool"/> 每步從 FoodFlakes 複製一份給 steer Job 讀，Job 不碰 FoodFlakes 本身。
    /// 吃到哪一片由每條魚寫進自己的輸出槽位，主執行緒在 Job 完成後才從 FoodFlakes 移除，平行 Job 之間不會互搶。
    /// </summary>
    internal struct FishFoodSampler
    {
        /// <summary>xyz 為位置，w 為狀態：0 漂浮、1 下沉、2 沉在底砂上。</summary>
        [ReadOnly] public NativeArray<float4> Points;
        /// <summary>對應 FoodFlakes 的槽位，吃掉時交回。</summary>
        [ReadOnly] public NativeArray<int> Slots;
        public int Count;
        /// <summary>察覺飼料的距離（公尺）。</summary>
        public float DetectRadius;
        /// <summary>魚中心離飼料（夾進可活動範圍後）小於「頭尾力臂 + 這個距離」就算吃到。</summary>
        public float EatDistance;
        /// <summary>進食時的興奮程度，以受驚的速度加成套在游速上（不觸發逃竄）。</summary>
        public float Excitement;
        /// <summary>一餐最多吃幾片：每吃一片飽足度 +1，還能再吃下一整片時才追飼料。</summary>
        public float Capacity;
        /// <summary>飽足度每秒下降的量。</summary>
        public float DigestRate;

        public bool Valid => Count > 0 && Points.IsCreated && Slots.IsCreated;
    }
}
