#ifndef AQUARIUM_PLANT_INSTANCING_INCLUDED
#define AQUARIUM_PLANT_INSTANCING_INCLUDED

// 水草的 instance 資料（AQ-59）：PlantField 依「物種 × 變體」排序後寫進同一個 StructuredBuffer，
// 每批以 Graphics.RenderMeshPrimitives 繪製，shader 以 SV_InstanceID + _PlantInstanceOffset 取出自己的資料。
// 不經過 URP 的 instancing 巨集，物件矩陣直接由這裡提供；每株是等比縮放，法線只需旋轉後正規化。
// 結構與 C# 的 PlantField.GpuInstance 對應（80 bytes）。

struct PlantInstance
{
    float4x4 objectToWorld;
    float4 data; // x = 色調內插（0 = TintA、1 = TintB），y = 擺動相位 0～1，z = 縮放，w = 保留
};

StructuredBuffer<PlantInstance> _PlantInstances;
uint _PlantInstanceOffset;

PlantInstance LoadPlantInstance(uint instanceID)
{
    return _PlantInstances[instanceID + _PlantInstanceOffset];
}

float3 PlantObjectToWorld(PlantInstance instance, float3 positionOS)
{
    return mul(instance.objectToWorld, float4(positionOS, 1.0)).xyz;
}

float3 PlantObjectToWorldDirection(PlantInstance instance, float3 directionOS)
{
    return normalize(mul((float3x3)instance.objectToWorld, directionOS));
}

float3 PlantRootWS(PlantInstance instance)
{
    return instance.objectToWorld._m03_m13_m23;
}

#endif
