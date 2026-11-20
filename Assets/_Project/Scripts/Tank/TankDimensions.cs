using System.Collections.Generic;
using Aquarium.Water;
using UnityEngine;

namespace Aquarium.Tank
{
    /// <summary>
    /// 缸體尺寸（AQ-160）：魚缸外部尺寸的唯一來源，執行期可以換尺寸（照片重建的 tank.innerSizeM、每座魚缸的存檔）。
    ///
    /// 缸體本身（玻璃、矽利康、缸架、底床、水體、水面、游動範圍、燈具與兩盞燈）以 Build Test Scene 相同的公式重新擺放；
    /// 其他依缸體位置擺放的物件分兩類：anchored 相對缸體中心依各軸比例移動（過濾器出水口、打氣石、光柱的燈、背板），
    /// framed 相對缸體中心依寬度與高度較大的比例等比移動（觀賞攝影機，取景跟著缸變大）。
    /// 讀取缸體範圍的系統（流場、光柱、攝影機、魚群、生成器）每次都讀 WorldBounds，換尺寸後自動跟上。
    /// 換尺寸時位置依比例縮放、物件尺寸不變（造景與水草由照片重建或存檔重新擺放）。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class TankDimensions : MonoBehaviour
    {
        /// <summary>原本的 90×45×45 cm 缸：承載量（WaterQualityProfile.capacity）以這個容積為準。</summary>
        public static readonly Vector3 ReferenceOuterSize = new Vector3(0.9f, 0.45f, 0.45f);
        /// <summary>支援的外部尺寸範圍（公尺）。</summary>
        public static readonly Vector3 MinOuterSize = new Vector3(0.3f, 0.2f, 0.2f);
        public static readonly Vector3 MaxOuterSize = new Vector3(1.8f, 0.8f, 0.8f);

        [Tooltip("外部尺寸（寬、高、深，公尺）")]
        [SerializeField] private Vector3 outerSize = new Vector3(0.9f, 0.45f, 0.45f);
        [SerializeField] private float glassThickness = 0.008f;
        [Tooltip("水面離缸頂的距離（公尺）")]
        [SerializeField] private float waterSurfaceGap = 0.03f;
        [Tooltip("燈具離缸頂的高度（公尺，45 cm 高的缸）；其他高度依比例縮放，攝影機拉近時燈具仍在畫面中")]
        [SerializeField] private float fixtureGap = 0.22f;

        [Header("缸體")]
        [SerializeField] private Transform stand;
        [SerializeField] private Transform glassBottom, glassFront, glassBack, glassLeft, glassRight;
        [Tooltip("四角矽利康，依 (x, z) = (-,-) (-,+) (+,-) (+,+) 的順序")]
        [SerializeField] private Transform[] seams = new Transform[0];
        [SerializeField] private SubstrateHeightfield substrate;
        [SerializeField] private WaterBody water;
        [SerializeField] private Transform waterSurface;
        [SerializeField] private SwimBounds swimBounds;
        [SerializeField] private Transform fixture;
        [SerializeField] private Transform[] keyLights = new Transform[0];

        [Header("依缸體比例移動的物件")]
        [SerializeField] private List<Transform> anchored = new List<Transform>();
        [SerializeField] private List<Transform> framed = new List<Transform>();
        [Tooltip("依缸體寬、高縮放的平面（背板）")]
        [SerializeField] private List<Transform> panels = new List<Transform>();

        public static TankDimensions Active { get; private set; }

        public Vector3 OuterSize => outerSize;
        /// <summary>燈具外殼（可能為 null）；倒飼料的罐子據此留在燈具下方。</summary>
        public Transform Fixture => fixture;
        public float GlassThickness => glassThickness;
        /// <summary>缸內淨尺寸（寬、高、深）：左右與前後扣兩片玻璃、高度扣底面玻璃。</summary>
        public Vector3 InnerSize => new Vector3(outerSize.x - glassThickness * 2f, outerSize.y - glassThickness, outerSize.z - glassThickness * 2f);
        /// <summary>水位（缸內高度的比例）。</summary>
        public float WaterLevel01 => Mathf.Clamp01((InnerSize.y - waterSurfaceGap) / Mathf.Max(0.01f, InnerSize.y));
        /// <summary>承載量倍率：容積相對 90×45×45 cm 的比例（原本的缸正好是 1）。</summary>
        public float CapacityScale => CapacityScaleFor(outerSize);

        public static float CapacityScaleFor(Vector3 outer) =>
            outer == ReferenceOuterSize ? 1f : outer.x * outer.y * outer.z / (ReferenceOuterSize.x * ReferenceOuterSize.y * ReferenceOuterSize.z);

        /// <summary>缸內淨尺寸 → 外部尺寸。</summary>
        public Vector3 OuterFromInner(Vector3 inner) => new Vector3(inner.x + glassThickness * 2f, inner.y + glassThickness, inner.z + glassThickness * 2f);

        /// <summary>缸底玻璃上緣的中心（底床原點；換尺寸時不動）。</summary>
        public Vector3 BottomCenter => transform.position + Vector3.up * glassThickness;

        private void OnEnable() => Active = this;

        private void OnDisable()
        {
            if (Active == this) Active = null;
        }

        /// <summary>由 Build Test Scene 設定參考（不改變任何物件）。</summary>
        public void Bind(Vector3 outer, float glass, float surfaceGap, float fixtureHeight, Transform standBox,
            Transform bottom, Transform front, Transform back, Transform left, Transform right, Transform[] seamBoxes,
            SubstrateHeightfield heightfield, WaterBody waterBody, Transform surface, SwimBounds bounds, Transform fixtureBox, Transform[] lights)
        {
            outerSize = outer;
            glassThickness = glass;
            waterSurfaceGap = surfaceGap;
            fixtureGap = fixtureHeight;
            stand = standBox;
            glassBottom = bottom;
            glassFront = front;
            glassBack = back;
            glassLeft = left;
            glassRight = right;
            seams = seamBoxes;
            substrate = heightfield;
            water = waterBody;
            waterSurface = surface;
            swimBounds = bounds;
            fixture = fixtureBox;
            keyLights = lights;
        }

        public void AddAnchored(Transform item)
        {
            // 重新執行 Setup 選單時舊物件已刪除：先清掉失效的參考。
            anchored.RemoveAll(t => t == null);
            if (item != null && !anchored.Contains(item)) anchored.Add(item);
        }

        public void AddFramed(Transform item)
        {
            framed.RemoveAll(t => t == null);
            if (item != null && !framed.Contains(item)) framed.Add(item);
        }

        public void AddPanel(Transform item)
        {
            panels.RemoveAll(t => t == null);
            if (item != null && !panels.Contains(item)) panels.Add(item);
        }

        /// <summary>夾在支援範圍內的外部尺寸。</summary>
        public static Vector3 ClampOuter(Vector3 outer) => Vector3.Max(MinOuterSize, Vector3.Min(MaxOuterSize, outer));

        /// <summary>
        /// 換成指定的外部尺寸與水位（缸內高度的比例；≤ 0 時保留目前的水面距離）。尺寸相同時不做事。
        /// </summary>
        public void Resize(Vector3 outer, float waterLevel01 = -1f)
        {
            outer = ClampOuter(outer);
            var gap = waterLevel01 > 0f ? Mathf.Clamp((outer.y - glassThickness) * (1f - Mathf.Clamp01(waterLevel01)), 0.005f, outer.y * 0.5f) : waterSurfaceGap;
            if (outer == outerSize && Mathf.Approximately(gap, waterSurfaceGap)) return;

            var oldCenter = Center(outerSize);
            var ratio = new Vector3(outer.x / outerSize.x, outer.y / outerSize.y, outer.z / outerSize.z);
            var frame = Mathf.Max(ratio.x, ratio.y);
            outerSize = outer;
            waterSurfaceGap = gap;
            var newCenter = Center(outerSize);

            foreach (var item in anchored)
                if (item != null) item.position = newCenter + Vector3.Scale(item.position - oldCenter, ratio);
            foreach (var item in framed)
                if (item != null) item.position = newCenter + (item.position - oldCenter) * frame;
            foreach (var item in panels)
                if (item != null)
                {
                    item.position = newCenter + Vector3.Scale(item.position - oldCenter, ratio);
                    item.localScale = Vector3.Scale(item.localScale, new Vector3(ratio.x, ratio.y, 1f));
                }
            ApplyTank();
            Physics.SyncTransforms();
        }

        private Vector3 Center(Vector3 outer) => transform.position + Vector3.up * (outer.y * 0.5f);

        /// <summary>以 Build Test Scene 相同的公式擺放缸體（原點：transform 在缸架頂面中心）。</summary>
        private void ApplyTank()
        {
            var origin = transform.position;
            var standHeight = origin.y;
            var w = outerSize.x;
            var h = outerSize.y;
            var d = outerSize.z;
            var g = glassThickness;
            var halfWidth = w * 0.5f;
            var halfDepth = d * 0.5f;

            if (stand != null)
            {
                stand.position = new Vector3(origin.x, standHeight * 0.5f, origin.z);
                stand.localScale = new Vector3(w + 0.06f, standHeight, d + 0.04f);
            }
            Box(glassBottom, new Vector3(0f, g * 0.5f, 0f), new Vector3(w, g, d));
            Box(glassFront, new Vector3(0f, h * 0.5f, -(halfDepth - g * 0.5f)), new Vector3(w, h, g));
            Box(glassBack, new Vector3(0f, h * 0.5f, halfDepth - g * 0.5f), new Vector3(w, h, g));
            Box(glassLeft, new Vector3(-(halfWidth - g * 0.5f), h * 0.5f, 0f), new Vector3(g, h, d));
            Box(glassRight, new Vector3(halfWidth - g * 0.5f, h * 0.5f, 0f), new Vector3(g, h, d));
            for (var i = 0; i < seams.Length && i < 4; i++)
            {
                var x = i < 2 ? -1f : 1f;
                var z = i % 2 == 0 ? -1f : 1f;
                Box(seams[i], new Vector3(x * (halfWidth - g), h * 0.5f, z * (halfDepth - g)), new Vector3(0.003f, h - g, 0.003f));
            }

            var innerWidth = w - g * 2f;
            var innerDepth = d - g * 2f;
            var innerFloor = standHeight + g;
            var substrateHeight = 0f;
            if (substrate != null)
            {
                substrate.transform.position = new Vector3(origin.x, innerFloor, origin.z);
                substrate.Configure(new Vector2(innerWidth, innerDepth));
                substrateHeight = substrate.MinHeight;
            }
            var waterBottom = innerFloor + substrateHeight;
            var waterTop = standHeight + h - waterSurfaceGap;
            if (water != null)
            {
                water.transform.position = new Vector3(origin.x, waterBottom + (waterTop - waterBottom) * 0.5f, origin.z);
                water.Configure(Vector3.zero, new Vector3(innerWidth, waterTop - waterBottom, innerDepth));
            }
            if (waterSurface != null)
            {
                waterSurface.position = new Vector3(origin.x, waterTop, origin.z);
                waterSurface.localScale = new Vector3(innerWidth / 10f, 1f, innerDepth / 10f);
            }
            if (swimBounds != null) swimBounds.Configure(outerSize, g, substrateHeight, waterSurfaceGap);

            // 原本的 45 cm 缸正好是 fixtureGap。
            var fixtureY = standHeight + h + (h == ReferenceOuterSize.y ? fixtureGap : fixtureGap * h / ReferenceOuterSize.y);
            if (fixture != null)
            {
                fixture.position = new Vector3(origin.x, fixtureY, origin.z);
                fixture.localScale = new Vector3(Mathf.Max(0.1f, w - 0.1f), fixture.localScale.y, fixture.localScale.z);
            }
            for (var i = 0; i < keyLights.Length; i++)
            {
                if (keyLights[i] == null) continue;
                var side = keyLights.Length == 1 ? 0f : (i == 0 ? -1f : 1f);
                keyLights[i].position = new Vector3(origin.x + side * w * 0.25f, fixtureY - 0.03f, keyLights[i].position.z);
            }
        }

        private void Box(Transform box, Vector3 offset, Vector3 size)
        {
            if (box == null) return;
            box.position = transform.position + offset;
            box.localScale = size;
        }
    }
}
