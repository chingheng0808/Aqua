using Aquarium.Plants;
using Aquarium.Tank;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace Aquarium.Fish
{
    /// <summary>
    /// 網格建表（AQ-24）。計數排序是循序的，必須在 <see cref="FishSteerJob"/> 之前完成，
    /// 由 FishSchool 以 Job dependency 串接。
    ///
    /// CompileSynchronously：Editor 預設是背景編譯 Burst，編好之前 Job 會以 Mono 執行，
    /// 驗證與效能量測會量到錯的東西。同步編譯只影響 Editor 的第一次排程。
    /// </summary>
    [BurstCompile(CompileSynchronously = true)]
    internal struct FishGridBuildJob : IJob
    {
        public int Count;
        public FishNeighborGrid Grid;
        [ReadOnly] public NativeArray<float3> Positions;
        public NativeArray<int> CellStart;
        public NativeArray<int> CellFish;

        public void Execute() => FishNeighborSearch.Build(Count, Positions, Grid, CellStart, CellFish);
    }

    /// <summary>
    /// 每條魚的 steering，平行執行。每個 index 只寫自己的輸出槽位與導航狀態；
    /// 鄰居暫存區是「每條魚一段」，所以標記 NativeDisableParallelForRestriction。
    /// </summary>
    [BurstCompile(CompileSynchronously = true)]
    internal struct FishSteerJob : IJobParallelFor
    {
        public int Count;
        public float DeltaTime;
        public FishWaterVolume Water;
        public int ObstacleCount;
        public bool UseGrid;
        public FishNeighborGrid Grid;

        [ReadOnly] public NativeArray<float3> Positions;
        [ReadOnly] public NativeArray<float3> Forwards;
        [ReadOnly] public NativeArray<float> Speeds;
        [ReadOnly] public NativeArray<FishSteeringParams> Parameters;
        [ReadOnly] public NativeArray<FishObstacleData> Obstacles;
        public PlantCoverSampler Cover;
        [ReadOnly] public NativeArray<int> CellStart;
        [ReadOnly] public NativeArray<int> CellFish;

        public NativeArray<FishNavState> NavStates;
        public NativeArray<float3> DesiredForwards;
        public NativeArray<float> SpeedLimits;
        public NativeArray<int> NeighborCounts;

        [NativeDisableParallelForRestriction] public NativeArray<int> NeighborIndices;
        [NativeDisableParallelForRestriction] public NativeArray<float> NeighborSqrDistances;
        /// <summary>每條魚的健康（AQ-113），0～1。</summary>
        [ReadOnly] public NativeArray<float> Vitality;
        /// <summary>飼料片（AQ-121）。</summary>
        public FishFoodSampler Food;
        /// <summary>每條魚這一步吃到的飼料槽位，沒吃到為 −1。</summary>
        public NativeArray<int> Eaten;

        public void Execute(int index)
        {
            FishSteering.SteerOne(index, Count, Positions, Forwards, Speeds, Parameters, NavStates,
                DesiredForwards, SpeedLimits, NeighborCounts, NeighborIndices, NeighborSqrDistances,
                Water, DeltaTime, Obstacles, ObstacleCount, UseGrid, Grid, CellStart, CellFish, Cover, Food, Eaten);
            SpeedLimits[index] = math.min(SpeedLimits[index], FishSteering.VitalitySpeedLimit(Parameters[index].BurstSpeed, Vitality[index]));
        }
    }
}
