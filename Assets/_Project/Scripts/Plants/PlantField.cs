using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace Aquarium.Plants
{
    /// <summary>一株水草的資料。場景只存這些數值，不為每株建立 GameObject。</summary>
    [Serializable]
    public struct PlantInstance
    {
        /// <summary><see cref="PlantField.Species"/> 的索引。</summary>
        public int species;
        public int variant;
        /// <summary>根部的世界座標。</summary>
        public Vector3 position;
        /// <summary>繞 Y 軸旋轉（度）。</summary>
        public float yaw;
        public float scale;
        /// <summary>色調內插：0 = TintA、1 = TintB。</summary>
        public float tint;

        /// <summary>附生（AQ-75）：附著的造景物 ID；0 = 種在底砂上。</summary>
        public int host;
        /// <summary>附生時根部在造景物本地座標的位置；世界座標 <see cref="position"/> 由造景物姿態推得。</summary>
        public Vector3 localPosition;
        /// <summary>附生時生長方向（表面法線）在造景物本地座標的方向。</summary>
        public Vector3 localNormal;
        /// <summary>生長方向（世界座標）；零向量視為朝上（底砂上的水草與舊資料）。</summary>
        public Vector3 normal;

        /// <summary>還沒長完的比例（AQ-131）：0 = 成株、1 = 剛種下。舊資料沒有這個欄位時為 0，也就是成株。</summary>
        public float immaturity;

        public bool IsAttached => host != 0;
    }

    /// <summary>
    /// 水草的資料清單與繪製（AQ-59）。
    ///
    /// 資料變動時依「物種 × 變體」排序寫進一個 GraphicsBuffer，每批以 Graphics.RenderMeshPrimitives 繪製一次，
    /// shader 以 SV_InstanceID + 偏移取出矩陣（見 PlantInstancing.hlsl）。每幀只提交既有的批次，不配置記憶體。
    /// 在 RenderPipelineManager.beginCameraRendering 提交，編輯模式的 Scene 視窗也看得到。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class PlantField : MonoBehaviour
    {
        [Tooltip("這片水草用到的物種；每株以索引引用，場景檔較精簡")]
        [SerializeField] private List<PlantProfile> species = new List<PlantProfile>();
        [SerializeField] private List<PlantInstance> instances = new List<PlantInstance>();

        [Header("草皮距離淡出（公尺）")]
        [Tooltip("草皮在這個距離開始往根部收合")]
        [Min(0f)] [SerializeField] private float carpetFadeStart = 2.5f;
        [Tooltip("超過這個距離完全不畫，整批剔除")]
        [Min(0f)] [SerializeField] private float carpetFadeEnd = 3.5f;

        [Header("擺動")]
        [Tooltip("水流達到這個速度時，水草彎到該物種的最大角度（m/s）")]
        [Min(0.005f)] [SerializeField] private float swayReferenceSpeed = PlantSway.DefaultReferenceSpeed;

        [Header("魚的軟障礙（AQ-74）")]
        [Tooltip("水草覆蓋格的邊長（公尺）")]
        [Min(0.005f)] [SerializeField] private float coverCellSize = 0.02f;
        [Tooltip("每株有莖草（每叢）對所在格密度的貢獻")]
        [Min(0f)] [SerializeField] private float stemCoverWeight = 0.35f;
        [Tooltip("每株帶狀葉對所在格密度的貢獻")]
        [Min(0f)] [SerializeField] private float ribbonCoverWeight = 0.25f;

        [Header("生長（AQ-131）")]
        [Tooltip("新種下的水草還沒長完的比例：0 = 直接是成株（驗收場景）、遊戲場景種下時從小株開始長")]
        [Range(0f, 1f)] [SerializeField] private float newPlantImmaturity;

        [Header("除錯")]
        [Tooltip("選取時在每株根部畫標記")]
        [SerializeField] private bool drawRoots = true;

        /// <summary>80 bytes，與 PlantInstancing.hlsl 的 PlantInstance 對應。</summary>
        private struct GpuInstance
        {
            public float4x4 ObjectToWorld;
            public float4 Data;
        }

        private sealed class Batch
        {
            public Mesh Mesh;
            public Material Material;
            public int Offset;
            public int Count;
            public Bounds Bounds;
            public bool CastShadows;
            public bool IsCarpet;
            public MaterialPropertyBlock Properties;
            public int Species;
            public Vector2Int Cell;
        }

        private sealed class SpatialGroup { public Batch Aggregate; public int Start, Count; }
        private readonly List<SpatialGroup> spatialGroups = new List<SpatialGroup>();
        private readonly Plane[] cameraPlanes = new Plane[6];
        private static Vector2Int CellOf(Vector3 p) => new Vector2Int(Mathf.FloorToInt(p.x / .2f), Mathf.FloorToInt(p.z / .2f));
        private static bool FullyInside(Plane[] planes, Bounds bounds)
        {
            foreach (var plane in planes)
            {
                var n = plane.normal; var e = bounds.extents;
                if (plane.GetDistanceToPoint(bounds.center) < Mathf.Abs(n.x)*e.x + Mathf.Abs(n.y)*e.y + Mathf.Abs(n.z)*e.z) return false;
            }
            return true;
        }

        /// <summary>剛種下時的大小（相對成株）；生長以等比例縮放呈現（AQ-131）。</summary>
        public const float MinGrowthScale = 0.35f;
        /// <summary>生長分成的階段數：階段改變時才重寫 GPU 資料，不每幀重建。</summary>
        public const int GrowthStages = 64;

        private static readonly int InstancesId = Shader.PropertyToID("_PlantInstances");
        private static readonly int OffsetId = Shader.PropertyToID("_PlantInstanceOffset");
        private static readonly int TintAId = Shader.PropertyToID("_TintA");
        private static readonly int TintBId = Shader.PropertyToID("_TintB");
        private static readonly int FadeRangeId = Shader.PropertyToID("_FadeRange");
        private static readonly int PlantStyleId = Shader.PropertyToID("_PlantStyle");
        private static readonly int SwayParamsId = Shader.PropertyToID("_SwayParams");
        private static readonly int PaleId = Shader.PropertyToID("_PlantPale");

        private static readonly List<PlantField> enabledFields = new List<PlantField>();
        private readonly List<Batch> batches = new List<Batch>();
        private GraphicsBuffer buffer;
        private bool dirty = true;
        /// <summary>只有生長階段改變（排序與批次不變）：原地重寫 GPU 資料，不重建批次（AQ-131）。</summary>
        private bool growthDirty;
        private int[] gpuOrder = Array.Empty<int>();
        private NativeArray<GpuInstance> gpuData;
        private readonly List<float> speciesPale = new List<float>();
        private bool coverDirty = true;
        private NativeArray<float2> cover;
        private float2 coverMin;
        private int2 coverSize;
        private JobHandle coverReaders;

        public IReadOnlyList<PlantProfile> Species => species;
        public int Count => instances.Count;
        /// <summary>目前的批次數，也就是每台攝影機的 draw call 數（不含陰影）。</summary>
        public int BatchCount => batches.Count;
        /// <summary>最近一次提交時，通過剔除而實際繪製的批次數。</summary>
        public int LastSubmittedBatches { get; private set; }
        public int LastSubmittedInstances { get; private set; }
        /// <summary>最近一幀提交（含資料變動時的重建）在主執行緒配置的位元組數。</summary>
        public long LastFrameAllocatedBytes { get; private set; }
        private int allocationFrame = -1;
        private static readonly Unity.Profiling.ProfilerMarker SubmitMarker = new Unity.Profiling.ProfilerMarker("Aquarium.PlantField.Submit");

        public PlantInstance this[int index] => instances[index];

        /// <summary>新種下的水草還沒長完的比例（AQ-131）。</summary>
        public float NewPlantImmaturity
        {
            get => newPlantImmaturity;
            set => newPlantImmaturity = Mathf.Clamp01(value);
        }

        /// <summary>最近一次生長造成的 GPU 資料重寫次數（驗證用：只有階段改變時才重寫）。</summary>
        public int GrowthRefreshCount { get; private set; }

        /// <summary>生長階段：0 = 剛種下、GrowthStages = 成株。</summary>
        public static int GrowthStage(float immaturity) => Mathf.RoundToInt((1f - Mathf.Clamp01(immaturity)) * GrowthStages);

        /// <summary>目前的大小（相對成株），以生長階段量化。</summary>
        public static float GrowthScale(float immaturity) => Mathf.Lerp(MinGrowthScale, 1f, (float)GrowthStage(immaturity) / GrowthStages);

        /// <summary>設定一株還沒長完的比例；生長階段改變時下一次繪製前重寫 GPU 資料（不重建批次）。</summary>
        public void SetImmaturity(int index, float value)
        {
            var instance = instances[index];
            value = Mathf.Clamp01(value);
            var changed = GrowthStage(instance.immaturity) != GrowthStage(value);
            instance.immaturity = value;
            instances[index] = instance;
            if (changed)
            {
                growthDirty = true;
                Wallpaper.WallpaperChangeBus.Notify();
            }
        }

        /// <summary>物種的褪色程度（0～1，AQ-131）：光照或養分不足時由生長元件設定。</summary>
        public float PaleOf(int speciesIndex) => speciesIndex >= 0 && speciesIndex < speciesPale.Count ? speciesPale[speciesIndex] : 0f;

        public void SetSpeciesPale(int speciesIndex, float pale)
        {
            if (speciesIndex < 0) return;
            while (speciesPale.Count <= speciesIndex) speciesPale.Add(0f);
            pale = Mathf.Clamp01(pale);
            if (Mathf.Abs(speciesPale[speciesIndex] - pale) < 1e-4f) return;
            speciesPale[speciesIndex] = pale;
            foreach (var batch in batches)
                if (batch.Species == speciesIndex) batch.Properties.SetFloat(PaleId, pale);
        }

        /// <summary>新增一株；物種不在清單中時自動加入。回傳索引。</summary>
        public int Add(PlantProfile profile, int variant, Vector3 position, float yaw, float scale, float tint)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            var index = species.IndexOf(profile);
            if (index < 0)
            {
                species.Add(profile);
                index = species.Count - 1;
            }
            instances.Add(new PlantInstance
            {
                species = index,
                variant = Mathf.Clamp(variant, 0, Mathf.Max(0, profile.VariantCount - 1)),
                position = position,
                yaw = yaw,
                scale = scale,
                tint = Mathf.Clamp01(tint),
                immaturity = newPlantImmaturity,
            });
            SetDirty();
            return instances.Count - 1;
        }

        /// <summary>
        /// 新增一株附生水草（AQ-75）：根部與生長方向以造景物本地座標記錄，世界座標由 hostLocalToWorld 推得。
        /// 回傳索引。
        /// </summary>
        public int AddAttached(PlantProfile profile, int variant, int hostId, Matrix4x4 hostLocalToWorld,
            Vector3 localPosition, Vector3 localNormal, float yaw, float scale, float tint)
        {
            var index = Add(profile, variant, hostLocalToWorld.MultiplyPoint3x4(localPosition), yaw, scale, tint);
            var instance = instances[index];
            instance.host = hostId;
            instance.localPosition = localPosition;
            instance.localNormal = localNormal.normalized;
            instance.normal = hostLocalToWorld.MultiplyVector(localNormal).normalized;
            instances[index] = instance;
            return index;
        }

        /// <summary>造景物的姿態改變後呼叫：重算所有啟用中 PlantField 裡附著在它上面的水草的世界座標。</summary>
        public static void MoveHosted(int hostId, Matrix4x4 localToWorld)
        {
            if (hostId == 0) return;
            foreach (var field in enabledFields) field.MoveHostedLocal(hostId, localToWorld);
        }

        private void MoveHostedLocal(int hostId, Matrix4x4 localToWorld)
        {
            for (var i = 0; i < instances.Count; i++)
            {
                var instance = instances[i];
                if (instance.host != hostId) continue;
                instance.position = localToWorld.MultiplyPoint3x4(instance.localPosition);
                instance.normal = localToWorld.MultiplyVector(instance.localNormal).normalized;
                instances[i] = instance;
                SetDirty();
            }
        }

        /// <summary>找出附著在指定造景物上的水草，結果寫入 results（先清空）。</summary>
        public int QueryHosted(int hostId, List<int> results)
        {
            results.Clear();
            if (hostId == 0) return 0;
            for (var i = 0; i < instances.Count; i++) if (instances[i].host == hostId) results.Add(i);
            return results.Count;
        }

        /// <summary>刪除一株。以最後一株補位（順序會變），索引在呼叫後失效。</summary>
        public void RemoveAt(int index)
        {
            var last = instances.Count - 1;
            instances[index] = instances[last];
            instances.RemoveAt(last);
            SetDirty();
        }

        /// <summary>一次刪除多株；索引可以任意順序，重複的會忽略。</summary>
        public void RemoveAll(List<int> indices)
        {
            indices.Sort();
            for (var i = indices.Count - 1; i >= 0; i--)
            {
                if (i < indices.Count - 1 && indices[i] == indices[i + 1]) continue;
                RemoveAt(indices[i]);
            }
        }

        public void Clear()
        {
            instances.Clear();
            SetDirty();
        }

        /// <summary>
        /// 找出根部在 XZ 平面距離 center 不超過 radius 的水草，結果寫入 results（先清空）。
        /// substrateOnly 為 true 時略過附生在造景物上的水草。
        /// </summary>
        public int QueryRadius(Vector3 center, float radius, List<int> results, PlantProfile only = null, bool substrateOnly = false)
        {
            results.Clear();
            var onlyIndex = only != null ? species.IndexOf(only) : -1;
            if (only != null && onlyIndex < 0) return 0;
            var radiusSq = radius * radius;
            for (var i = 0; i < instances.Count; i++)
            {
                var instance = instances[i];
                if (onlyIndex >= 0 && instance.species != onlyIndex) continue;
                if (substrateOnly && instance.host != 0) continue;
                var dx = instance.position.x - center.x;
                var dz = instance.position.z - center.z;
                if (dx * dx + dz * dz <= radiusSq) results.Add(i);
            }
            return results.Count;
        }

        /// <summary>找出根部在三維空間距離 center 不超過 radius 的水草（附生水草的間距與擦除用），結果寫入 results（先清空）。</summary>
        public int QuerySphere(Vector3 center, float radius, List<int> results, PlantProfile only = null)
        {
            results.Clear();
            var onlyIndex = only != null ? species.IndexOf(only) : -1;
            if (only != null && onlyIndex < 0) return 0;
            var radiusSq = radius * radius;
            for (var i = 0; i < instances.Count; i++)
            {
                var instance = instances[i];
                if (onlyIndex >= 0 && instance.species != onlyIndex) continue;
                if ((instance.position - center).sqrMagnitude <= radiusSq) results.Add(i);
            }
            return results.Count;
        }

        /// <summary>
        /// 找出與資料完全相同（物種、變體、位置）的水草索引；找不到回傳 -1。復原與重做用。
        /// 附生水草比對附著的造景物與本地座標，不受造景物之後移動的影響。
        /// </summary>
        public int FindIndex(PlantInstance instance)
        {
            for (var i = instances.Count - 1; i >= 0; i--)
            {
                var other = instances[i];
                if (other.species != instance.species || other.variant != instance.variant || other.host != instance.host) continue;
                var delta = instance.host != 0 ? other.localPosition - instance.localPosition : other.position - instance.position;
                if (delta.sqrMagnitude < 1e-12f) return i;
            }
            return -1;
        }

        /// <summary>以既有資料加回一株（物種索引對應這片水草的物種清單）。</summary>
        public int Restore(PlantInstance instance)
        {
            if (instance.species < 0 || instance.species >= species.Count) return -1;
            instances.Add(instance);
            SetDirty();
            return instances.Count - 1;
        }

        /// <summary>各物種的數量（依 <see cref="Species"/> 的順序）。</summary>
        public int CountOf(int speciesIndex)
        {
            var count = 0;
            foreach (var instance in instances) if (instance.species == speciesIndex) count++;
            return count;
        }

        /// <summary>資料在外部被直接修改（例如 Inspector）後呼叫，下一次繪製前重建批次。</summary>
        public void MarkDirty() => SetDirty();

        private void SetDirty()
        {
            dirty = true;
            coverDirty = true;
        }

        /// <summary>
        /// 建立水草覆蓋格的取樣器（AQ-74）；資料變動後第一次呼叫時重建。取樣器交給 Job 後要以
        /// <see cref="AddCoverReader"/> 登記，重建或釋放前會先等它完成。
        /// </summary>
        public PlantCoverSampler CreateCoverSampler()
        {
            if (coverDirty) RebuildCover();
            return new PlantCoverSampler { Cells = cover, Min = coverMin, CellSize = coverCellSize, Size = coverSize };
        }

        public void AddCoverReader(JobHandle handle) => coverReaders = JobHandle.CombineDependencies(coverReaders, handle);

        /// <summary>
        /// 依有莖草與帶狀葉的佔地重建覆蓋格：每株在佔地半徑（至少 1.5 格）內的格子加上物種權重、冠層取最高的葉尖，
        /// 再做一次 3×3 平均讓邊緣平滑。草皮與莫絲很矮、附生水草不在底砂上，不列入。
        /// </summary>
        private void RebuildCover()
        {
            coverDirty = false;
            coverReaders.Complete();
            coverReaders = default;
            if (cover.IsCreated) cover.Dispose();
            coverSize = int2.zero;

            var min = new float2(float.PositiveInfinity);
            var max = new float2(float.NegativeInfinity);
            foreach (var instance in instances)
            {
                if (CoverWeight(instance) <= 0f) continue;
                var xz = new float2(instance.position.x, instance.position.z);
                min = math.min(min, xz);
                max = math.max(max, xz);
            }
            if (min.x > max.x) return;
            var margin = 0.05f;
            coverMin = min - margin;
            coverSize = (int2)math.ceil((max - min + margin * 2f) / coverCellSize);
            var cells = new NativeArray<float2>(coverSize.x * coverSize.y, Allocator.Temp);
            for (var i = 0; i < cells.Length; i++) cells[i] = new float2(0f, float.NegativeInfinity);
            foreach (var instance in instances)
            {
                var weight = CoverWeight(instance);
                if (weight <= 0f) continue;
                var profile = species[instance.species];
                var mesh = profile.Variants[Mathf.Clamp(instance.variant, 0, profile.VariantCount - 1)];
                var scale = Mathf.Max(0.01f, instance.scale);
                var bounds = mesh.bounds;
                var radius = Mathf.Max(Mathf.Max(bounds.extents.x, bounds.extents.z) * scale, coverCellSize * 1.5f);
                var top = instance.position.y + bounds.max.y * scale;
                var center = new float2(instance.position.x, instance.position.z);
                var lo = math.max((int2)math.floor((center - radius - coverMin) / coverCellSize), 0);
                var hi = math.min((int2)math.floor((center + radius - coverMin) / coverCellSize), coverSize - 1);
                for (var z = lo.y; z <= hi.y; z++)
                for (var x = lo.x; x <= hi.x; x++)
                {
                    var cellCenter = coverMin + (new float2(x, z) + 0.5f) * coverCellSize;
                    if (math.distancesq(cellCenter, center) > radius * radius) continue;
                    var cell = cells[z * coverSize.x + x];
                    cells[z * coverSize.x + x] = new float2(cell.x + weight, math.max(cell.y, top));
                }
            }
            cover = new NativeArray<float2>(cells.Length, Allocator.Persistent);
            for (var z = 0; z < coverSize.y; z++)
            for (var x = 0; x < coverSize.x; x++)
            {
                var sum = 0f;
                var top = float.NegativeInfinity;
                for (var dz = -1; dz <= 1; dz++)
                for (var dx = -1; dx <= 1; dx++)
                {
                    var cx = x + dx;
                    var cz = z + dz;
                    if (cx < 0 || cz < 0 || cx >= coverSize.x || cz >= coverSize.y) continue;
                    var cell = cells[cz * coverSize.x + cx];
                    sum += cell.x;
                    if (dx == 0 && dz == 0) top = cell.y;
                }
                cover[z * coverSize.x + x] = new float2(Mathf.Clamp01(sum / 9f), top);
            }
            cells.Dispose();
        }

        private float CoverWeight(PlantInstance instance)
        {
            if (instance.host != 0 || instance.species < 0 || instance.species >= species.Count) return 0f;
            var profile = species[instance.species];
            if (profile == null || profile.VariantCount == 0) return 0f;
            if (profile.Variants[Mathf.Clamp(instance.variant, 0, profile.VariantCount - 1)] == null) return 0f;
            switch (profile.Kind)
            {
                case PlantKind.Stem: return stemCoverWeight;
                case PlantKind.Ribbon: return ribbonCoverWeight;
                default: return 0f;
            }
        }

        private void OnEnable()
        {
            SetDirty();
            if (!enabledFields.Contains(this)) enabledFields.Add(this);
            RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
        }

        private void OnDisable()
        {
            enabledFields.Remove(this);
            RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
            ReleaseBuffer();
            coverReaders.Complete();
            coverReaders = default;
            if (cover.IsCreated) cover.Dispose();
            coverDirty = true;
        }

        private void OnValidate() => SetDirty();

        private void ReleaseBuffer()
        {
            buffer?.Release();
            buffer = null;
            batches.Clear();
            spatialGroups.Clear();
            if (gpuData.IsCreated) gpuData.Dispose();
            gpuOrder = Array.Empty<int>();
            growthDirty = false;
        }

        private void OnBeginCameraRendering(ScriptableRenderContext context, Camera camera)
        {
            if (camera.cameraType == CameraType.Preview || camera.cameraType == CameraType.Reflection) return;
            // 量測（AQ-73）：同一幀多台攝影機的提交時間與配置量累加。
            if (allocationFrame != Time.frameCount)
            {
                allocationFrame = Time.frameCount;
                LastFrameAllocatedBytes = Aquarium.Settings.ManagedAllocationCounter.Supported ? 0 : -1;
            }
            var before = Aquarium.Settings.ManagedAllocationCounter.Read();
            using (SubmitMarker.Auto()) Submit(camera);
            if (before >= 0) LastFrameAllocatedBytes += Aquarium.Settings.ManagedAllocationCounter.Delta(before);
        }

        private void Submit(Camera camera)
        {
            if (dirty) Rebuild();
            else if (growthDirty) RefreshGrowth();
            if (buffer == null) return;

            var submitted = 0;
            LastSubmittedInstances = 0;
            GeometryUtility.CalculateFrustumPlanes(camera, cameraPlanes);
            var cameraPosition = camera.transform.position;
            foreach (var group in spatialGroups)
            {
                var batch = group.Aggregate;
                if (batch.IsCarpet && carpetFadeEnd > 0f && batch.Bounds.SqrDistance(cameraPosition) > carpetFadeEnd * carpetFadeEnd) continue;
                // 投影草仍交由Unity處理陰影視錐；不能用攝影機剔除而讓鏡外陰影消失。
                if (batch.CastShadows || FullyInside(cameraPlanes, batch.Bounds)) { DrawBatch(camera, batch); submitted++; continue; }
                for (var i=group.Start; i<group.Start+group.Count; i++)
                    if (GeometryUtility.TestPlanesAABB(cameraPlanes, batches[i].Bounds)) { DrawBatch(camera, batches[i]); submitted++; }
            }
            LastSubmittedBatches = submitted;
        }

        private void DrawBatch(Camera camera, Batch batch)
        {
            LastSubmittedInstances += batch.Count;
            var parameters = new RenderParams(batch.Material) { camera=camera, worldBounds=batch.Bounds, matProps=batch.Properties,
                shadowCastingMode=batch.CastShadows?ShadowCastingMode.On:ShadowCastingMode.Off, receiveShadows=true, layer=gameObject.layer };
            Graphics.RenderMeshPrimitives(parameters, batch.Mesh, 0, batch.Count);
        }

        /// <summary>依物種 × 變體排序，重建 GPU 緩衝與批次表。只在資料變動時執行。</summary>
        private void Rebuild()
        {
            dirty = false;
            ReleaseBuffer();
            spatialGroups.Clear();
            if (instances.Count == 0) return;

            // 依（物種, 變體）分組；無效的物種或網格略過。
            var order = new List<int>(instances.Count);
            for (var i = 0; i < instances.Count; i++)
            {
                var instance = instances[i];
                if (instance.species < 0 || instance.species >= species.Count) continue;
                var profile = species[instance.species];
                if (profile == null || profile.Material == null || profile.VariantCount == 0) continue;
                if (profile.Variants[Mathf.Clamp(instance.variant, 0, profile.VariantCount - 1)] == null) continue;
                order.Add(i);
            }
            if (order.Count == 0) return;
            order.Sort((a, b) =>
            {
                var ia = instances[a];
                var ib = instances[b];
                if (ia.species != ib.species) return ia.species.CompareTo(ib.species);
                if (ia.variant != ib.variant) return ia.variant.CompareTo(ib.variant);
                if (species[ia.species].CastShadows) return 0;
                var ca=CellOf(ia.position); var cb=CellOf(ib.position);
                return ca.x!=cb.x?ca.x.CompareTo(cb.x):ca.y.CompareTo(cb.y);
            });

            gpuOrder = order.ToArray();
            gpuData = new NativeArray<GpuInstance>(order.Count, Allocator.Persistent);
            var data = gpuData;
            growthDirty = false;
            Batch current = null;
            for (var k = 0; k < order.Count; k++)
            {
                var instance = instances[order[k]];
                var profile = species[instance.species];
                var variant = Mathf.Clamp(instance.variant, 0, profile.VariantCount - 1);
                var mesh = profile.Variants[variant];
                if (current == null || current.Mesh != mesh || current.Material != profile.Material || current.Species != instance.species || (!profile.CastShadows && current.Cell != CellOf(instance.position)))
                {
                    current = new Batch
                    {
                        Mesh = mesh,
                        Material = profile.Material,
                        Offset = k,
                        CastShadows = profile.CastShadows,
                        IsCarpet = profile.Kind == PlantKind.Carpet,
                        Bounds = new Bounds(instance.position, Vector3.zero),
                        Properties = new MaterialPropertyBlock(),
                        Species = instance.species,
                        Cell = CellOf(instance.position),
                    };
                    current.Properties.SetFloat(PaleId, PaleOf(instance.species));
                    current.Properties.SetInteger(OffsetId, k);
                    current.Properties.SetColor(TintAId, profile.TintA);
                    current.Properties.SetColor(TintBId, profile.TintB);
                    current.Properties.SetVector(PlantStyleId, StyleOf(profile.Kind));
                    current.Properties.SetVector(SwayParamsId, (Vector4)PlantSway.Parameters(profile, swayReferenceSpeed));
                    current.Properties.SetVector(FadeRangeId, current.IsCarpet
                        ? new Vector4(carpetFadeStart, Mathf.Max(carpetFadeEnd, carpetFadeStart + 0.01f), 0f, 0f)
                        : Vector4.zero);
                    batches.Add(current);
                }
                current.Count++;

                var scale = Mathf.Max(0.01f, instance.scale);
                var up = instance.normal.sqrMagnitude > 1e-6f ? instance.normal.normalized : Vector3.up;
                data[k] = GpuData(instance);
                // 範圍含網格尺寸，並預留水流彎曲的空間（網格最高處可以往任一方向倒下）。
                // 以成株的大小計算，生長只會變大到這個範圍，原地重寫資料時不必更新範圍。
                var meshBounds = mesh.bounds;
                var reach = Mathf.Max(meshBounds.extents.x, meshBounds.extents.z, meshBounds.size.y) * scale;
                current.Bounds.Encapsulate(new Bounds(instance.position + up * (meshBounds.center.y * scale),
                    new Vector3(reach * 2f, meshBounds.size.y * scale + reach, reach * 2f)));
            }

            SpatialGroup group=null;
            for (int i=0;i<batches.Count;i++)
            {
                var b=batches[i];
                if (group==null || group.Aggregate.Mesh!=b.Mesh || group.Aggregate.Material!=b.Material || group.Aggregate.Species!=b.Species)
                {
                    group=new SpatialGroup { Start=i, Aggregate=new Batch { Mesh=b.Mesh, Material=b.Material, Offset=b.Offset,
                        Properties=b.Properties, Bounds=b.Bounds, CastShadows=b.CastShadows, IsCarpet=b.IsCarpet, Species=b.Species } };
                    spatialGroups.Add(group);
                }
                group.Count++; group.Aggregate.Count+=b.Count; group.Aggregate.Bounds.Encapsulate(b.Bounds);
            }
            buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, order.Count, 80) { name = "PlantField_Instances" };
            buffer.SetData(data);
            foreach (var batch in batches) batch.Properties.SetBuffer(InstancesId, buffer);
        }

        /// <summary>一株的 GPU 資料：大小含生長階段（AQ-131）。</summary>
        private static GpuInstance GpuData(in PlantInstance instance)
        {
            var scale = Mathf.Max(0.01f, instance.scale) * GrowthScale(instance.immaturity);
            // 附生水草（AQ-75）沿表面法線生長：先繞自身 Y 軸轉 yaw，再把 +Y 轉到法線方向。
            var up = instance.normal.sqrMagnitude > 1e-6f ? instance.normal.normalized : Vector3.up;
            var rotation = Quaternion.FromToRotation(Vector3.up, up) * Quaternion.Euler(0f, instance.yaw, 0f);
            return new GpuInstance
            {
                ObjectToWorld = Matrix4x4.TRS(instance.position, rotation, Vector3.one * scale),
                Data = new float4(instance.tint, Phase(instance.position), scale, 0f),
            };
        }

        /// <summary>只有生長階段改變：依既有排序原地重寫 GPU 資料，批次與範圍不變，不配置記憶體。</summary>
        private void RefreshGrowth()
        {
            growthDirty = false;
            if (buffer == null || !gpuData.IsCreated || gpuOrder.Length != gpuData.Length) return;
            for (var k = 0; k < gpuOrder.Length; k++)
                if (gpuOrder[k] < instances.Count) gpuData[k] = GpuData(instances[gpuOrder[k]]);
            buffer.SetData(gpuData);
            GrowthRefreshCount++;
        }

        /// <summary>
        /// shader 的每批樣式：x = 葉脈樣式（有莖草羽狀、帶狀葉平行、草皮無），
        /// y = 高度 AO 倍率（草皮不投影，根部要暗得多）。
        /// </summary>
        private static Vector4 StyleOf(PlantKind kind)
        {
            switch (kind)
            {
                case PlantKind.Stem: return new Vector4(0f, 1f, 0f, 0f);
                case PlantKind.Ribbon: return new Vector4(1f, 1f, 0f, 0f);
                default: return new Vector4(2f, 2.2f, 0f, 0f);
            }
        }

        /// <summary>每株的擺動相位：由位置雜湊，重建不會改變。</summary>
        private static float Phase(Vector3 position)
        {
            var h = math.hash(new float3(position) * 1000f);
            return (h & 0xFFFF) / 65535f;
        }

        private void OnDrawGizmosSelected()
        {
            if (!drawRoots) return;
            Gizmos.color = new Color(0.4f, 1f, 0.4f, 0.8f);
            // 數千株時只畫部分，避免 Scene 視窗卡頓。
            var step = Mathf.Max(1, instances.Count / 2000);
            for (var i = 0; i < instances.Count; i += step)
            {
                var p = instances[i].position;
                Gizmos.DrawLine(p, p + Vector3.up * 0.01f);
            }
        }
    }
}
