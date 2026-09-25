using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace Aquarium.Fish
{
    /// <summary>
    /// 均勻網格的尺寸資訊，覆蓋整個水域。
    ///
    /// 格子邊長刻意取感知半徑的 1/3，而不是整個感知半徑：
    /// 燈科魚的感知半徑（0.245 m）超過缸深一半，以感知半徑為邊長時 3×3×3 格就是整個缸，
    /// 查詢不會比全配對快。改用小格子由內往外逐圈搜尋，找滿 maxNeighbors 條就提前停止。
    ///
    /// 只放數值型別：blittable，可直接搬進 Job。
    /// </summary>
    internal readonly struct FishNeighborGrid
    {
        /// <summary>
        /// 感知半徑切成幾格。實測 2～8 等分在 200／400 條魚時耗時差異在 10% 以內，3 最快。
        /// </summary>
        public const int CellsPerRadius = 3;

        /// <summary>
        /// 魚數達到此值才改用網格，以下走全配對。
        ///
        /// 這個缸小、魚群密：100 條魚的群體直徑只有約 0.2 m，第 10 近的同伴約在 0.08 m 外，
        /// 要確定找齊就得掃過大半個魚群，網格省下的比較次數被格子走訪的成本抵掉。
        /// 實測（Editor／Mono）鄰居查詢耗時：100 條全配對 0.133 ms、網格 0.169 ms；
        /// 200 條全配對 0.601 ms、網格 0.331 ms。交叉點約在 128 條。
        /// </summary>
        public const int MinFishCount = 128;

        /// <summary>格子總數上限。感知半徑被調得極小時格子會暴增，超過就放大格子。</summary>
        public const int MaxCells = 4096;

        public readonly float3 Origin;
        public readonly float CellSize;
        public readonly int SizeX;
        public readonly int SizeY;
        public readonly int SizeZ;

        public int CellCount => SizeX * SizeY * SizeZ;

        public FishNeighborGrid(float3 min, float3 size, float maxNeighborRadius)
        {
            var cell = Mathf.Max(maxNeighborRadius / CellsPerRadius, 1e-3f);
            var x = CellsAlong(size.x, cell);
            var y = CellsAlong(size.y, cell);
            var z = CellsAlong(size.z, cell);
            while (x * y * z > MaxCells)
            {
                cell *= 1.5f;
                x = CellsAlong(size.x, cell);
                y = CellsAlong(size.y, cell);
                z = CellsAlong(size.z, cell);
            }
            Origin = min;
            CellSize = cell;
            SizeX = x;
            SizeY = y;
            SizeZ = z;
        }

        private static int CellsAlong(float length, float cell) => Mathf.Max(1, Mathf.CeilToInt(length / cell));

        /// <summary>
        /// 位置所在的格子座標。水域外的點（例如剛被外部傳送出缸）夾到最近的邊緣格子，
        /// 不會讓索引越界。
        /// </summary>
        public void CellOf(float3 position, out int x, out int y, out int z)
        {
            var cell = (int3)math.floor((position - Origin) / CellSize);
            x = math.clamp(cell.x, 0, SizeX - 1);
            y = math.clamp(cell.y, 0, SizeY - 1);
            z = math.clamp(cell.z, 0, SizeZ - 1);
        }

        public int Index(int x, int y, int z) => (z * SizeY + y) * SizeX + x;
    }

    /// <summary>
    /// 網格鄰居查詢。全部是 static 純函式、只吃陣列與 blittable struct。
    ///
    /// 資料是計數排序後的扁平陣列：
    /// <list type="bullet">
    /// <item>cellStart[c] ～ cellStart[c + 1] - 1：格子 c 內的魚在 cellFish 中的範圍（長度 CellCount + 1）</item>
    /// <item>cellFish：依格子排好的魚索引（長度 ≥ 魚數）</item>
    /// </list>
    /// 建表是循序的（<see cref="FishGridBuildJob"/>），查詢彼此獨立、在 <see cref="FishSteerJob"/> 中平行執行，
    /// 兩者以 Job dependency 串接。
    /// </summary>
    internal static class FishNeighborSearch
    {
        /// <summary>以計數排序重建網格。O(魚數 + 格子數)，不配置記憶體。</summary>
        internal static void Build(int count, NativeArray<float3> positions, in FishNeighborGrid grid,
            NativeArray<int> cellStart, NativeArray<int> cellFish)
        {
            var cells = grid.CellCount;
            for (var c = 0; c <= cells; c++) cellStart[c] = 0;

            // ① 計數：先放在 cellStart[c + 1]，前綴和之後 cellStart[c] 就是格子 c 的起點。
            for (var i = 0; i < count; i++)
            {
                grid.CellOf(positions[i], out var x, out var y, out var z);
                cellStart[grid.Index(x, y, z) + 1] += 1;
            }
            for (var c = 0; c < cells; c++) cellStart[c + 1] += cellStart[c];

            // ② 放置：把 cellStart[c] 當游標往後推，放完後它會等於格子 c 的終點（= c + 1 的起點）。
            for (var i = 0; i < count; i++)
            {
                grid.CellOf(positions[i], out var x, out var y, out var z);
                var cell = grid.Index(x, y, z);
                cellFish[cellStart[cell]] = i;
                cellStart[cell] += 1;
            }

            // ③ 游標往右移一格還原成起點表，不需要第二個陣列。
            for (var c = cells; c > 0; c--) cellStart[c] = cellStart[c - 1];
            cellStart[0] = 0;
        }

        /// <summary>
        /// 找出感知半徑內最近的 MaxNeighbors 條同種魚，結果與 <see cref="FishSteering.FindNeighbors"/> 的全配對相同
        /// （距離相等時的取捨可能不同）。
        ///
        /// 由自己所在的格子往外一圈一圈搜尋。第 r 圈（切比雪夫距離 r 的格子）中任何一點
        /// 至少距離 (r − 1) × 格子邊長，所以已經找滿、且第 r 圈的最近可能距離
        /// 不小於目前第 N 近的距離時，就可以停止。
        /// </summary>
        internal static int FindNeighbors(int i, NativeArray<float3> positions, NativeArray<FishSteeringParams> parameters,
            in FishNeighborGrid grid, NativeArray<int> cellStart, NativeArray<int> cellFish,
            NativeArray<int> indices, NativeArray<float> sqrDistances, int offset, int stride)
        {
            var p = parameters[i];
            if (p.NeighborRadius <= 0f) return 0;

            var position = positions[i];
            var capacity = math.min(p.MaxNeighbors, stride);
            var radiusSqr = p.NeighborRadius * p.NeighborRadius;
            var neighborCount = 0;
            var worstSlot = -1;

            grid.CellOf(position, out var hx, out var hy, out var hz);
            var maxRing = (int)math.ceil(p.NeighborRadius / grid.CellSize) + 1;
            for (var ring = 0; ring <= maxRing; ring++)
            {
                if (ring > 0)
                {
                    // 第 ring 圈的格子都在「已掃過的 (2·ring − 1)³ 方塊」之外，
                    // 所以其中任何一點的距離，都不小於魚到這個方塊邊界的最短距離。
                    // 用魚在格子內的實際位置計算，比保守的 (ring − 1) × 邊長緊將近一格，能更早停止。
                    var nearest = DistanceToBoxEdge(position, grid, hx, hy, hz, ring - 1);
                    if (nearest * nearest > radiusSqr) break;
                    if (neighborCount == capacity && nearest * nearest >= sqrDistances[offset + worstSlot]) break;
                }

                var x0 = math.max(hx - ring, 0);
                var x1 = math.min(hx + ring, grid.SizeX - 1);
                var y0 = math.max(hy - ring, 0);
                var y1 = math.min(hy + ring, grid.SizeY - 1);
                var z0 = math.max(hz - ring, 0);
                var z1 = math.min(hz + ring, grid.SizeZ - 1);
                for (var z = z0; z <= z1; z++)
                {
                    var onShellZ = z == hz - ring || z == hz + ring;
                    for (var y = y0; y <= y1; y++)
                    {
                        var onShellYZ = onShellZ || y == hy - ring || y == hy + ring;
                        for (var x = x0; x <= x1; x++)
                        {
                            // 只掃這一圈的外殼，內部已在前幾圈掃過。
                            if (!onShellYZ && x != hx - ring && x != hx + ring) continue;

                            var cell = grid.Index(x, y, z);
                            var end = cellStart[cell + 1];
                            for (var k = cellStart[cell]; k < end; k++)
                            {
                                var j = cellFish[k];
                                if (j == i) continue;
                                if (parameters[j].SpeciesId != p.SpeciesId) continue;
                                var sqr = math.lengthsq(positions[j] - position);
                                if (sqr > radiusSqr) continue;

                                if (neighborCount < capacity)
                                {
                                    indices[offset + neighborCount] = j;
                                    sqrDistances[offset + neighborCount] = sqr;
                                    neighborCount++;
                                    if (neighborCount == capacity) worstSlot = FishSteering.FarthestSlot(sqrDistances, offset, capacity);
                                }
                                else if (sqr < sqrDistances[offset + worstSlot])
                                {
                                    indices[offset + worstSlot] = j;
                                    sqrDistances[offset + worstSlot] = sqr;
                                    worstSlot = FishSteering.FarthestSlot(sqrDistances, offset, capacity);
                                }
                            }
                        }
                    }
                }
            }
            return neighborCount;
        }

        /// <summary>
        /// 魚到「以自己格子為中心、向外 extent 圈的方塊」邊界的最短距離。
        /// 貼著網格外緣的方向沒有格子，不算在內；六個方向都沒有格子時回傳無限大。
        /// </summary>
        private static float DistanceToBoxEdge(float3 position, in FishNeighborGrid grid, int hx, int hy, int hz, int extent)
        {
            var nearest = float.PositiveInfinity;
            var cell = grid.CellSize;
            if (hx - extent > 0) nearest = math.min(nearest, position.x - (grid.Origin.x + (hx - extent) * cell));
            if (hx + extent < grid.SizeX - 1) nearest = math.min(nearest, grid.Origin.x + (hx + extent + 1) * cell - position.x);
            if (hy - extent > 0) nearest = math.min(nearest, position.y - (grid.Origin.y + (hy - extent) * cell));
            if (hy + extent < grid.SizeY - 1) nearest = math.min(nearest, grid.Origin.y + (hy + extent + 1) * cell - position.y);
            if (hz - extent > 0) nearest = math.min(nearest, position.z - (grid.Origin.z + (hz - extent) * cell));
            if (hz + extent < grid.SizeZ - 1) nearest = math.min(nearest, grid.Origin.z + (hz + extent + 1) * cell - position.z);
            // 出界的魚被夾到邊緣格子，實際位置可能在方塊外，距離會是負值；保守地當成 0。
            return math.max(0f, nearest);
        }
    }
}
