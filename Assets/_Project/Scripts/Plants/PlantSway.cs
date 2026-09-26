using Unity.Mathematics;

namespace Aquarium.Plants
{
    /// <summary>
    /// 水草擺動公式的 C# 版本（AQ-62），與 Shaders/PlantSway.hlsl 逐行對應，供驗證與之後的 CPU 查詢使用。
    /// 修改其中一邊時，另一邊要一起改；Validate Plant Sway 會以 compute shader 比對兩者。
    /// </summary>
    public static class PlantSway
    {
        /// <summary>水流達到這個速度時彎到最大角度（m/s）。</summary>
        public const float DefaultReferenceSpeed = 0.08f;

        /// <summary>每批交給 shader 的參數：x = 最大彎曲（弧度，已乘 1 - 剛性），y = 擾動比例，z = 參考流速。</summary>
        public static float4 Parameters(PlantProfile profile, float referenceSpeed = DefaultReferenceSpeed) =>
            new float4(math.radians(profile.MaxBendDegrees) * (1f - profile.Stiffness), profile.Flutter, referenceSpeed, 0f);

        public static float3 Rotate(float3 v, float3 axis, float angle)
        {
            math.sincos(angle, out var s, out var c);
            return v * c + math.cross(axis, v) * s + axis * math.dot(axis, v) * (1f - c);
        }

        /// <summary>傾倒向量：方向 = 往哪裡倒（水平），長度 = 葉尖的彎曲角（弧度）。</summary>
        public static float3 Tilt(float3 flow, float phase, float height01, float time, float4 swayParams)
        {
            var horizontal = flow.xz;
            var speed = math.length(horizontal);
            var strength = math.saturate(speed / math.max(swayParams.z, 1e-3f));
            var direction = speed > 1e-5f ? horizontal / speed : new float2(1f, 0f);
            var flutter = swayParams.y * (0.15f + strength);
            var wave = math.sin(time * (1.3f + strength * 2f) + phase * 6.2831853f + height01 * 2.5f);
            var sideWave = math.sin(time * 1.7f + phase * 12.566371f + height01 * 3.1f);
            var along = swayParams.x * (strength + flutter * 0.35f * wave);
            var side = swayParams.x * flutter * 0.2f * sideWave;
            return new float3(direction.x, 0f, direction.y) * along + new float3(-direction.y, 0f, direction.x) * side;
        }

        /// <summary>對世界座標的頂點套用擺動，回傳擺動後的位置。</summary>
        public static float3 Apply(float3 rootWS, float height01, float phase, float time, float3 flow, float4 swayParams,
            float3 positionWS)
        {
            var tilt = Tilt(flow, phase, height01, time, swayParams);
            var magnitude = math.length(tilt);
            if (magnitude < 1e-6f) return positionWS;
            var axis = math.cross(new float3(0f, 1f, 0f), tilt / magnitude);
            var angle = magnitude * math.pow(math.saturate(height01), 1.3f);
            return rootWS + Rotate(positionWS - rootWS, axis, angle);
        }
    }
}
