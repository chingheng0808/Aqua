using Unity.Collections;
using Unity.Mathematics;

namespace Aquarium.Plants
{
    /// <summary>
    /// 水草覆蓋格的唯讀取樣器（AQ-74），給魚的 steering Job 使用：XZ 平面的等距網格，
    /// 每格記錄水草密度（0～1）與冠層高度（該格最高的葉尖，世界 Y）。由 <see cref="PlantField.CreateCoverSampler"/> 建立。
    /// 魚在冠層以下時把茂密水草當成軟障礙物：稍微減速，並往稀疏處與冠層上方偏移，而不是硬性繞開。
    /// </summary>
    public struct PlantCoverSampler
    {
        /// <summary>x = 密度 0～1，y = 冠層高度（世界 Y）。</summary>
        [ReadOnly] public NativeArray<float2> Cells;
        public float2 Min;
        public float CellSize;
        public int2 Size;
        /// <summary>往稀疏處與上方偏移的權重（由魚群設定）。</summary>
        public float AvoidWeight;
        /// <summary>完全在茂密水草中時，速度上限是爆發速度的幾倍（由魚群設定）。</summary>
        public float SpeedFactor;

        public bool Valid => Cells.IsCreated && Size.x > 0 && Size.y > 0;

        /// <summary>雙線性取樣（格中心內插）；範圍外密度為零。</summary>
        public float2 Sample(float2 xz)
        {
            var f = (xz - Min) / CellSize - 0.5f;
            var i = (int2)math.floor(f);
            var t = f - i;
            var a = Cell(i);
            var b = Cell(i + new int2(1, 0));
            var c = Cell(i + new int2(0, 1));
            var d = Cell(i + new int2(1, 1));
            var density = math.lerp(math.lerp(a.x, b.x, t.x), math.lerp(c.x, d.x, t.x), t.y);
            // 冠層高度取四格中有水草者的最大值，避免和空格內插後被拉低。
            var top = math.max(math.max(a.y, b.y), math.max(c.y, d.y));
            return new float2(density, top);
        }

        /// <summary>密度對 XZ 的梯度（每公尺），中央差分。</summary>
        public float2 Gradient(float2 xz)
        {
            var h = CellSize;
            var dx = Sample(xz + new float2(h, 0f)).x - Sample(xz - new float2(h, 0f)).x;
            var dz = Sample(xz + new float2(0f, h)).x - Sample(xz - new float2(0f, h)).x;
            return new float2(dx, dz) / (2f * h);
        }

        private float2 Cell(int2 i)
        {
            if (i.x < 0 || i.y < 0 || i.x >= Size.x || i.y >= Size.y) return new float2(0f, float.NegativeInfinity);
            return Cells[i.y * Size.x + i.x];
        }
    }
}
