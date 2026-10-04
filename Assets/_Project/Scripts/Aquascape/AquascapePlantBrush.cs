using System.Collections.Generic;
using Aquarium.Plants;
using Aquarium.Tank;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Aquarium.Aquascape
{
    /// <summary>
    /// 水草筆刷（AQ-69）：調色盤選了水草時作用，所有改動都經過 <see cref="AquascapeOperations"/>（一筆 = 一次按下到放開）。
    ///
    /// 底砂上顯示貼合起伏的預覽圈。左鍵刷：每落一筆以 dart throwing 撒點，遵守各水草的最小間距
    /// （不同水草之間取兩者平均），可以混種；射線先打到造景物、或落在造景物佔地範圍內的點不種。
    /// Ctrl＋拖曳擦除同一種水草，Ctrl＋Shift 擦除所有水草。滾輪調半徑（1～10 cm），Shift＋滾輪調密度。
    /// 附生水草（AQ-75，例如莫絲）只種在造景物表面：在游標所在表面的切平面上撒點、沿法線投射回同一個造景物，
    /// 以三維距離檢查間距；游標在造景物上時橡皮擦也改用三維距離。
    /// Alt（Option）＋拖曳修剪（AQ-133）：範圍內接近成株的同種水草變矮，有莖草得到插枝、草皮得到分株，加進庫存；＋Shift 修剪所有水草。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AquascapePlantBrush : MonoBehaviour
    {
        [SerializeField] private AquascapeMode mode;
        [SerializeField] private AquascapeOperations operations;
        [SerializeField] private Camera viewCamera;
        [SerializeField] private Material ringMaterial;

        [Header("筆觸")]
        [Tooltip("游標移動超過半徑的這個比例才落下一筆")]
        [Range(0.1f, 1f)] [SerializeField] private float dabSpacing = 0.35f;
        [Tooltip("每筆最多嘗試的撒點次數")]
        [Min(1)] [SerializeField] private int maxAttemptsPerDab = 200;
        [SerializeField] private int seed = 69;
        [Tooltip("附生水草不種在朝下超過這個程度的表面（法線 y 分量的下限）")]
        [Range(-1f, 1f)] [SerializeField] private float minEpiphyteNormalY = -0.35f;

        private readonly List<int> query = new List<int>();
        private System.Random random;
        private LineRenderer ring;
        private bool painting;
        private bool hasLastDab;
        private Vector3 lastDab;
        private float scrollAccumulator;
        private InputAction pointAction, primaryAction, scrollAction, shiftAction, ctrlAction, altAction;
        private int strokeTrimmed, strokeYield;

        public bool IsPainting => painting;

        public void Configure(AquascapeMode aquascapeMode, AquascapeOperations aquascapeOperations, Camera camera, Material brushRing)
        {
            mode = aquascapeMode;
            operations = aquascapeOperations;
            viewCamera = camera;
            ringMaterial = brushRing;
        }

        private void OnEnable()
        {
            if (mode == null) mode = AquascapeMode.Current;
            if (operations == null) operations = GetComponent<AquascapeOperations>();
            if (viewCamera == null) viewCamera = Camera.main;
        }

        private void OnDisable()
        {
            if (painting && operations != null) operations.EndStroke();
            painting = false;
            if (ring != null) ring.enabled = false;
        }

        private void Update()
        {
            if (mode == null || !mode.IsActive || viewCamera == null || !BindActions()) return;
            var point = pointAction.ReadValue<Vector2>();
            Tick(new PlacementInput
            {
                Ray = viewCamera.ScreenPointToRay(point),
                OverUI = mode.IsPointerOverUI(point),
                PrimaryDown = primaryAction.WasPressedThisFrame(),
                PrimaryHeld = primaryAction.IsPressed(),
                PrimaryUp = primaryAction.WasReleasedThisFrame(),
                Scroll = scrollAction.ReadValue<Vector2>().y,
                Shift = shiftAction.IsPressed(),
                Ctrl = ctrlAction.IsPressed(),
                Alt = altAction != null && altAction.IsPressed(),
            });
        }

        private bool BindActions()
        {
            if (pointAction != null) return true;
            var map = mode.AquascapeMap;
            if (map == null) return false;
            pointAction = map.FindAction("Point");
            primaryAction = map.FindAction("Primary");
            scrollAction = map.FindAction("Scroll");
            shiftAction = map.FindAction("Shift");
            ctrlAction = map.FindAction("Ctrl");
            altAction = map.FindAction("Alt");
            return pointAction != null;
        }

        /// <summary>處理一幀的輸入；驗證以固定步長直接呼叫。</summary>
        public void Tick(PlacementInput input)
        {
            var profile = mode != null && mode.IsActive ? mode.Selected as PlantProfile : null;
            if (profile == null || operations == null || operations.Plants == null)
            {
                if (painting) { operations?.EndStroke(); painting = false; }
                if (ring != null) ring.enabled = false;
                return;
            }
            mode.ToolCapturesScroll = true;
            random ??= new System.Random(seed);

            var steps = ScrollSteps(input.Scroll);
            if (steps != 0)
            {
                if (input.Shift) mode.SetBrush(mode.BrushRadius, mode.BrushDensity + 0.1f * steps);
                else mode.SetBrush(mode.BrushRadius * Mathf.Pow(1.15f, steps), mode.BrushDensity);
            }

            RaycastHit hit = default;
            HardscapeObject hitObject = null;
            var hasHit = !input.OverUI && HardscapeObject.Raycast(input.Ray, 10f, null, out hit, out _, out hitObject);
            UpdateRing(hasHit, hasHit ? hit.point : Vector3.zero, hitObject != null ? hit.normal : Vector3.up, hitObject != null, input.Ctrl || input.Alt);

            if (input.PrimaryDown && hasHit && !painting)
            {
                operations.BeginStroke();
                painting = true;
                hasLastDab = false;
                strokeTrimmed = strokeYield = 0;
            }
            if (painting && input.PrimaryHeld && hasHit &&
                (!hasLastDab || (hit.point - lastDab).sqrMagnitude > Sq(mode.BrushRadius * dabSpacing)))
            {
                if (input.Alt)
                {
                    strokeTrimmed += Trim(hit.point, mode.BrushRadius, input.Shift ? null : profile, out var yield, onHardscape: hitObject != null);
                    strokeYield += yield;
                }
                else if (input.Ctrl) Erase(hit.point, mode.BrushRadius, input.Shift ? null : profile, onHardscape: hitObject != null);
                else if (profile.Epiphyte) { if (hitObject != null) PaintAttached(profile, hitObject, hit.point, hit.normal, mode.BrushRadius, mode.BrushDensity); }
                else Paint(profile, hit.point, mode.BrushRadius, mode.BrushDensity);
                lastDab = hit.point;
                hasLastDab = true;
            }
            if (painting && (input.PrimaryUp || !input.PrimaryHeld))
            {
                operations.EndStroke();
                painting = false;
            }
            if (input.Alt)
            {
                mode.SetToolStatus($"修剪（{(input.Shift ? "所有水草" : profile.DisplayName)}）｜半徑 {mode.BrushRadius * 100f:F1} cm｜" +
                                   (strokeTrimmed > 0 ? $"這一筆修剪 {strokeTrimmed} 株、得到插枝或分株 {strokeYield}" : "接近成株的水草才能修剪") + "｜放開 Alt 回到筆刷");
                return;
            }
            mode.SetToolStatus(input.Ctrl
                ? $"橡皮擦（{(input.Shift ? "所有水草" : profile.DisplayName)}）｜半徑 {mode.BrushRadius * 100f:F1} cm｜放開 Ctrl 回到筆刷"
                : $"筆刷：{profile.DisplayName}{(profile.Epiphyte ? "（附生：刷在石頭或沉木上）" : string.Empty)}｜半徑 {mode.BrushRadius * 100f:F1} cm、密度 {mode.BrushDensity:P0}｜滾輪調半徑、Shift＋滾輪調密度｜Ctrl 擦除（＋Shift 全部）｜Alt 修剪");
        }

        /// <summary>在圓內撒點：只種在底砂上，避開造景物，並與既有水草保持間距。回傳種下的數量。</summary>
        public int Paint(PlantProfile profile, Vector3 center, float radius, float density)
        {
            random ??= new System.Random(seed);
            var field = operations.Plants;
            var spacing = profile.MinSpacing;
            // 目標數量：圓面積相對於「每株佔一個間距直徑的圓」的比例，乘上密度；嘗試次數取三倍。
            var target = Mathf.Max(1, Mathf.RoundToInt(density * radius * radius / (spacing * spacing * 0.25f) * 0.5f));
            var attempts = Mathf.Min(maxAttemptsPerDab, target * 3);
            var planted = 0;
            for (var i = 0; i < attempts && planted < target; i++)
            {
                var angle = (float)random.NextDouble() * Mathf.PI * 2f;
                var distance = radius * Mathf.Sqrt((float)random.NextDouble());
                var p = center + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * distance;
                var variant = random.Next(Mathf.Max(1, profile.VariantCount));
                var yaw = (float)random.NextDouble() * 360f;
                var scale = Mathf.Lerp(profile.ScaleRange.x, profile.ScaleRange.y, (float)random.NextDouble());
                var tint = (float)random.NextDouble();
                if (!HardscapeObject.Raycast(new Ray(p + Vector3.up, Vector3.down), 3f, null, out var ground, out var onSubstrate, out _) || !onSubstrate)
                    continue;
                if (UnderHardscape(ground.point)) continue;
                if (!HasRoom(field, ground.point, spacing)) continue;
                // 庫存用完（AQ-140）：AddPlant 拒絕時不計數並結束這一筆。
                if (operations.AddPlant(profile, variant, ground.point, yaw, scale, tint) < 0) break;
                planted++;
            }
            return planted;
        }

        /// <summary>
        /// 在造景物表面撒點種附生水草（AQ-75）：在 center 的切平面圓內取點，沿 -normal 投射回同一個造景物，
        /// 太朝下的表面不種，並以三維距離與既有水草保持間距。回傳種下的數量。
        /// </summary>
        public int PaintAttached(PlantProfile profile, HardscapeObject host, Vector3 center, Vector3 normal, float radius, float density)
        {
            random ??= new System.Random(seed);
            var field = operations.Plants;
            var spacing = profile.MinSpacing;
            var target = Mathf.Max(1, Mathf.RoundToInt(density * radius * radius / (spacing * spacing * 0.25f) * 0.5f));
            var attempts = Mathf.Min(maxAttemptsPerDab, target * 3);
            normal = normal.sqrMagnitude > 1e-6f ? normal.normalized : Vector3.up;
            var tangent = Vector3.Cross(normal, Mathf.Abs(normal.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            var bitangent = Vector3.Cross(normal, tangent);
            var planted = 0;
            for (var i = 0; i < attempts && planted < target; i++)
            {
                var angle = (float)random.NextDouble() * Mathf.PI * 2f;
                var distance = radius * Mathf.Sqrt((float)random.NextDouble());
                var p = center + (tangent * Mathf.Cos(angle) + bitangent * Mathf.Sin(angle)) * distance;
                var variant = random.Next(Mathf.Max(1, profile.VariantCount));
                var yaw = (float)random.NextDouble() * 360f;
                var scale = Mathf.Lerp(profile.ScaleRange.x, profile.ScaleRange.y, (float)random.NextDouble());
                var tint = (float)random.NextDouble();
                // 從表面外側往內投射；曲面上離切平面較遠的點也打得到。
                var ray = new Ray(p + normal * radius, -normal);
                if (!HardscapeObject.Raycast(ray, radius * 3f, null, out var surface, out _, out var surfaceObject) || surfaceObject != host)
                    continue;
                if (surface.normal.y < minEpiphyteNormalY) continue;
                if (!HasRoomAttached(field, surface.point, spacing)) continue;
                if (operations.AddAttachedPlant(profile, variant, host, surface.point, surface.normal, yaw, scale, tint) < 0) break;
                planted++;
            }
            return planted;
        }

        /// <summary>
        /// 擦除範圍內的水草；only 為 null 時擦除所有物種。onHardscape 為 true（游標在造景物上）時以三維距離判斷，
        /// 否則以 XZ 平面距離。回傳擦除的數量。
        /// </summary>
        public int Erase(Vector3 center, float radius, PlantProfile only, bool onHardscape = false)
        {
            if (onHardscape) operations.Plants.QuerySphere(center, radius, query, only);
            else operations.Plants.QueryRadius(center, radius, query, only);
            var count = query.Count;
            if (count > 0) operations.RemovePlants(query);
            return count;
        }

        /// <summary>
        /// 修剪範圍內的水草（AQ-133）；only 為 null 時修剪所有物種，判斷距離的方式與橡皮擦相同。
        /// 回傳修剪的株數，yield 為得到的插枝或分株數量。
        /// </summary>
        public int Trim(Vector3 center, float radius, PlantProfile only, out int yield, bool onHardscape = false)
        {
            if (onHardscape) operations.Plants.QuerySphere(center, radius, query, only);
            else operations.Plants.QueryRadius(center, radius, query, only);
            return operations.TrimPlants(query, out yield);
        }

        private static bool UnderHardscape(Vector3 point)
        {
            foreach (var item in HardscapeObject.Active)
            {
                if (item == null || !item.GetComponent<Collider>() || !item.GetComponent<Collider>().enabled) continue;
                var offset = point - item.transform.position;
                offset.y = 0f;
                if (offset.sqrMagnitude < Sq(item.FootprintRadius)) return true;
            }
            return false;
        }

        /// <summary>附生水草的間距：以三維距離比對，要求值同樣取兩者最小間距的平均。</summary>
        private bool HasRoomAttached(PlantField field, Vector3 point, float spacing)
        {
            field.QuerySphere(point, Mathf.Max(spacing, 0.03f), query);
            foreach (var index in query)
            {
                var other = field[index];
                var otherProfile = other.species >= 0 && other.species < field.Species.Count ? field.Species[other.species] : null;
                var required = (spacing + (otherProfile != null ? otherProfile.MinSpacing : spacing)) * 0.5f;
                if ((other.position - point).sqrMagnitude < required * required) return false;
            }
            return true;
        }

        private bool HasRoom(PlantField field, Vector3 point, float spacing)
        {
            // 查詢半徑取可能的最大需求（最大間距 3 cm），再逐株以兩者間距的平均比對。附生水草不佔底砂的位置。
            field.QueryRadius(point, Mathf.Max(spacing, 0.03f), query, null, substrateOnly: true);
            foreach (var index in query)
            {
                var other = field[index];
                var otherProfile = other.species >= 0 && other.species < field.Species.Count ? field.Species[other.species] : null;
                var required = (spacing + (otherProfile != null ? otherProfile.MinSpacing : spacing)) * 0.5f;
                var dx = other.position.x - point.x;
                var dz = other.position.z - point.z;
                if (dx * dx + dz * dz < required * required) return false;
            }
            return true;
        }

        private int ScrollSteps(float scroll)
        {
            scrollAccumulator += scroll;
            var steps = (int)scrollAccumulator;
            scrollAccumulator -= steps;
            if (Mathf.Abs(scroll) < 1e-5f) scrollAccumulator = 0f;
            return steps;
        }

        private void UpdateRing(bool visible, Vector3 center, Vector3 normal, bool onHardscape, bool erasing)
        {
            if (!visible)
            {
                if (ring != null) ring.enabled = false;
                return;
            }
            if (ring == null)
            {
                var go = new GameObject("__BrushRing");
                go.transform.SetParent(transform, false);
                ring = go.AddComponent<LineRenderer>();
                ring.loop = true;
                ring.useWorldSpace = true;
                ring.widthMultiplier = 0.0025f;
                ring.positionCount = 48;
                ring.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                ring.sharedMaterial = ringMaterial;
            }
            ring.enabled = true;
            ring.startColor = ring.endColor = erasing ? new Color(1f, 0.55f, 0.45f) : Color.white;
            if (onHardscape)
            {
                // 游標在造景物上：圈畫在表面的切平面上，略往外浮。
                var tangent = Vector3.Cross(normal, Mathf.Abs(normal.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
                var bitangent = Vector3.Cross(normal, tangent);
                for (var i = 0; i < 48; i++)
                {
                    var angle = i / 48f * Mathf.PI * 2f;
                    ring.SetPosition(i, center + normal * 0.003f + (tangent * Mathf.Cos(angle) + bitangent * Mathf.Sin(angle)) * mode.BrushRadius);
                }
                return;
            }
            var substrate = SubstrateHeightfield.Find(center);
            for (var i = 0; i < 48; i++)
            {
                var angle = i / 48f * Mathf.PI * 2f;
                var p = center + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * mode.BrushRadius;
                p.y = substrate != null ? substrate.SampleSurfaceY(p) + 0.003f : center.y;
                ring.SetPosition(i, p);
            }
        }

        private static float Sq(float x) => x * x;
    }
}
