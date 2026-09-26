using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Aquarium.Water
{
    /// <summary>
    /// 噪點動畫半透明光柱（AQ-39）：在 AQ-34 體積光之上補少量藝術性光柱。
    ///
    /// 每盞 Spot Light 在水面附近產生幾根光柱：從燈到水面的入射光經 Snell 折射後沿直線延伸到離開水體。
    /// 每根光柱只有一個四邊形，由 shader 沿軸向轉向攝影機（圓柱 billboard），側視不會看到薄邊。
    /// 顏色跟著燈的顏色、強度、開關與聚光錐角衰減，關燈即消失；與既有體積光各自開關、各自調強度。
    /// 幾何只在水體、燈位或參數改變時重建；平常每幀只比對顏色，沒有變化不上傳、不配置記憶體。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class LightShafts : MonoBehaviour
    {
        private const float WaterIor = 1.333f;
        internal const string MeshName = "Light Shafts";

        [SerializeField] private WaterBody water;
        [SerializeField] private Light[] lights = new Light[0];
        [SerializeField] private Material material;

        [Header("配置")]
        [Tooltip("每盞燈的光柱數")]
        [Range(1, 12)] [SerializeField] private int shaftsPerLight = 4;
        [Tooltip("光柱寬度範圍（公尺）")]
        [SerializeField] private Vector2 widthRange = new Vector2(0.025f, 0.07f);
        [Tooltip("光柱入水點在燈正下方水面的分佈半徑（公尺）")]
        [Min(0f)] [SerializeField] private float spreadRadius = 0.14f;
        [Tooltip("入水點與缸壁保持的最小距離（公尺）")]
        [Min(0f)] [SerializeField] private float wallMargin = 0.03f;
        [SerializeField] private int seed = 39;

        [Header("強度")]
        [Tooltip("整體強度倍率，與材質的 Intensity 相乘；0 為關閉")]
        [Min(0f)] [SerializeField] private float intensity = 1f;

        private struct Shaft
        {
            public int Light;
            public Vector3 Start, End;
            public float ConeWeight;
        }

        private readonly List<Shaft> shafts = new List<Shaft>();
        private Mesh mesh;
        private Color[] colors;
        private bool dirty = true;
        private Bounds cachedBounds;
        private Matrix4x4[] cachedLightPoses = new Matrix4x4[0];
        private float[] cachedSpotAngles = new float[0];

        internal int ShaftCount => shafts.Count;
        internal Vector3 GetShaftStart(int index) => shafts[index].Start;
        internal Vector3 GetShaftEnd(int index) => shafts[index].End;
        internal Color GetShaftColor(int index) => colors != null ? colors[index * 4] : Color.clear;

        public void Configure(WaterBody body, Light[] shaftLights, Material shaftMaterial)
        {
            water = body;
            lights = shaftLights ?? new Light[0];
            material = shaftMaterial;
            dirty = true;
            Refresh();
        }

        private void OnEnable()
        {
            dirty = true;
            Refresh();
        }

        private void OnDisable()
        {
            // domain reload 前也會呼叫：在這裡釋放 mesh，重新啟用時再重建，不會累積（對照 AQ-44）。
            var filter = GetComponent<MeshFilter>();
            if (filter != null && filter.sharedMesh == mesh) filter.sharedMesh = null;
            var meshRenderer = GetComponent<MeshRenderer>();
            if (meshRenderer != null) meshRenderer.enabled = false;
            if (mesh != null)
            {
                if (Application.isPlaying) Destroy(mesh); else DestroyImmediate(mesh);
                mesh = null;
            }
        }

        private void OnValidate() => dirty = true;

        private void Update() => Refresh();

        /// <summary>必要時重建幾何，並把燈光狀態寫進頂點色。</summary>
        internal void Refresh()
        {
            if (!isActiveAndEnabled || water == null || material == null) return;
            if (dirty || GeometryChanged()) Rebuild();
            UpdateColors();
        }

        private bool GeometryChanged()
        {
            if (water.WorldBounds != cachedBounds || lights.Length != cachedLightPoses.Length) return true;
            for (var i = 0; i < lights.Length; i++)
            {
                var pose = lights[i] != null ? lights[i].transform.localToWorldMatrix : Matrix4x4.zero;
                var angle = lights[i] != null ? lights[i].spotAngle : 0f;
                if (pose != cachedLightPoses[i] || angle != cachedSpotAngles[i]) return true;
            }
            return false;
        }

        private void Rebuild()
        {
            dirty = false;
            var bounds = water.WorldBounds;
            cachedBounds = bounds;
            if (cachedLightPoses.Length != lights.Length)
            {
                cachedLightPoses = new Matrix4x4[lights.Length];
                cachedSpotAngles = new float[lights.Length];
            }

            shafts.Clear();
            var random = new System.Random(seed);
            var widths = new List<float>();
            var phases = new List<float>();
            for (var l = 0; l < lights.Length; l++)
            {
                var light = lights[l];
                cachedLightPoses[l] = light != null ? light.transform.localToWorldMatrix : Matrix4x4.zero;
                cachedSpotAngles[l] = light != null ? light.spotAngle : 0f;
                if (light == null || light.type != LightType.Spot) continue;
                var origin = light.transform.position;
                var forward = light.transform.forward;
                // 只處理在水面上方往下照的燈。
                if (origin.y <= bounds.max.y || forward.y >= -0.05f) continue;
                var center = origin + forward * ((bounds.max.y - origin.y) / forward.y);
                for (var s = 0; s < Mathf.Clamp(shaftsPerLight, 1, 12); s++)
                {
                    var angle = (float)random.NextDouble() * Mathf.PI * 2f;
                    var radius = Mathf.Sqrt((float)random.NextDouble()) * spreadRadius;
                    var width = Mathf.Lerp(Mathf.Max(0.002f, widthRange.x), Mathf.Max(widthRange.x, widthRange.y),
                        (float)random.NextDouble());
                    var phase = (float)random.NextDouble();
                    var margin = wallMargin + width * 0.5f;
                    var entry = center + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * radius;
                    entry.x = Mathf.Clamp(entry.x, bounds.min.x + margin, bounds.max.x - margin);
                    entry.z = Mathf.Clamp(entry.z, bounds.min.z + margin, bounds.max.z - margin);
                    entry.y = bounds.max.y;

                    var incident = (entry - origin).normalized;
                    var axis = Refract(incident, WaterIor);
                    var length = ExitDistance(entry, axis, bounds);
                    if (length < 0.02f) continue;
                    // 聚光錐外側不給光柱：URP 的角度衰減在 inner 與 outer 之間平滑過渡。
                    var offAxis = Vector3.Angle(forward, incident);
                    var cone = 1f - Mathf.SmoothStep(0f, 1f,
                        Mathf.InverseLerp(light.innerSpotAngle * 0.5f, light.spotAngle * 0.5f, offAxis));
                    shafts.Add(new Shaft { Light = l, Start = entry, End = entry + axis * length, ConeWeight = cone });
                    widths.Add(width);
                    phases.Add(phase);
                }
            }
            BuildMesh(bounds, widths, phases);
        }

        /// <summary>空氣→水的 Snell 折射，水面法線朝上。光柱比入射光更接近垂直。</summary>
        internal static Vector3 Refract(Vector3 incident, float ior)
        {
            var eta = 1f / ior;
            var cosI = -Vector3.Dot(Vector3.up, incident);
            var k = 1f - eta * eta * (1f - cosI * cosI);
            return (eta * incident + (eta * cosI - Mathf.Sqrt(Mathf.Max(0f, k))) * Vector3.up).normalized;
        }

        private static float ExitDistance(Vector3 origin, Vector3 direction, Bounds bounds)
        {
            var exit = float.MaxValue;
            for (var axis = 0; axis < 3; axis++)
            {
                if (Mathf.Abs(direction[axis]) < 1e-6f) continue;
                var plane = direction[axis] > 0f ? bounds.max[axis] : bounds.min[axis];
                exit = Mathf.Min(exit, (plane - origin[axis]) / direction[axis]);
            }
            return exit == float.MaxValue ? 0f : Mathf.Max(0f, exit);
        }

        private void BuildMesh(Bounds bounds, List<float> widths, List<float> phases)
        {
            if (mesh == null)
            {
                // domain reload 後 mesh 參照遺失時，先釋放 MeshFilter 上的舊 mesh（AQ-44）。
                WaterParticleBatch.ReleaseOrphanMesh(GetComponent<MeshFilter>(), MeshName);
                mesh = new Mesh { name = MeshName, hideFlags = HideFlags.HideAndDontSave };
            }
            mesh.Clear();
            var count = shafts.Count;
            var vertices = new Vector3[count * 4];
            var normals = new Vector3[count * 4];
            var uv0 = new Vector2[count * 4];
            var uv1 = new Vector2[count * 4];
            var uv2 = new Vector3[count * 4];
            var indices = new int[count * 6];
            colors = new Color[count * 4];
            var owner = transform;
            for (var i = 0; i < count; i++)
            {
                var shaft = shafts[i];
                var start = owner.InverseTransformPoint(shaft.Start);
                var end = owner.InverseTransformPoint(shaft.End);
                var axis = owner.InverseTransformDirection((shaft.End - shaft.Start).normalized);
                var length = Vector3.Distance(shaft.Start, shaft.End);
                var v = i * 4;
                vertices[v] = start; vertices[v + 1] = start; vertices[v + 2] = end; vertices[v + 3] = end;
                uv0[v] = new Vector2(0f, 0f); uv0[v + 1] = new Vector2(1f, 0f);
                uv0[v + 2] = new Vector2(1f, 1f); uv0[v + 3] = new Vector2(0f, 1f);
                for (var j = 0; j < 4; j++)
                {
                    normals[v + j] = axis;
                    // 寬度、長度以世界公尺表示；入水點 XZ 供 shader 取樣水面漣漪，z 為逐柱相位。
                    uv1[v + j] = new Vector2(widths[i], length);
                    uv2[v + j] = new Vector3(shaft.Start.x, shaft.Start.z, phases[i]);
                }
                var t = i * 6;
                indices[t] = v; indices[t + 1] = v + 1; indices[t + 2] = v + 2;
                indices[t + 3] = v; indices[t + 4] = v + 2; indices[t + 5] = v + 3;
            }
            mesh.vertices = vertices;
            mesh.normals = normals;
            mesh.uv = uv0;
            mesh.SetUVs(1, uv1);
            mesh.SetUVs(2, uv2);
            mesh.colors = colors;
            mesh.triangles = indices;
            // 頂點在 shader 內才展開寬度，bounds 直接用水體範圍（轉回本地）。
            var local = new Bounds(owner.InverseTransformPoint(bounds.center), Vector3.zero);
            for (var c = 0; c < 8; c++)
                local.Encapsulate(owner.InverseTransformPoint(bounds.center + Vector3.Scale(bounds.extents + Vector3.one * 0.05f,
                    new Vector3((c & 1) == 0 ? -1 : 1, (c & 2) == 0 ? -1 : 1, (c & 4) == 0 ? -1 : 1))));
            mesh.bounds = local;

            GetComponent<MeshFilter>().sharedMesh = mesh;
            var meshRenderer = GetComponent<MeshRenderer>();
            meshRenderer.sharedMaterial = material;
            meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
            meshRenderer.receiveShadows = false;
            meshRenderer.lightProbeUsage = LightProbeUsage.Off;
            meshRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            meshRenderer.enabled = true;
        }

        private void UpdateColors()
        {
            if (colors == null || mesh == null) return;
            var changed = false;
            for (var i = 0; i < shafts.Count; i++)
            {
                var light = lights[shafts[i].Light];
                var color = Color.clear;
                if (light != null && light.isActiveAndEnabled)
                {
                    // 線性色 × Candela：燈的顏色、強度調整會直接反映在光柱上。
                    color = light.color.linear * (light.intensity * Mathf.Max(0f, intensity) * shafts[i].ConeWeight);
                    color.a = 1f;
                }
                var v = i * 4;
                if (colors[v] == color) continue;
                colors[v] = colors[v + 1] = colors[v + 2] = colors[v + 3] = color;
                changed = true;
            }
            if (changed) mesh.colors = colors;
        }
    }
}
