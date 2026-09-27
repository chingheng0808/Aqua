using System.Collections.Generic;
using Aquarium.Fish;
using Aquarium.Plants;
using Aquarium.Tank;
using Aquarium.Water;
using UnityEngine;

namespace Aquarium.Aquascape
{
    /// <summary>造景物的完整姿態，供造景操作記錄前後狀態（復原、存檔）。</summary>
    [System.Serializable]
    public struct HardscapePose
    {
        public Vector3 Contact;
        public bool OnSubstrate;
        public float Yaw;
        public Vector2 Tilt;
        public float Scale;

        public HardscapePose(Vector3 contact, bool onSubstrate, float yaw, Vector2 tilt, float scale)
        {
            Contact = contact;
            OnSubstrate = onSubstrate;
            Yaw = yaw;
            Tilt = tilt;
            Scale = scale;
        }
    }

    /// <summary>
    /// 放在缸裡的一個造景物（石頭或沉木，AQ-64）：網格、MeshCollider（供射線與疊放）與魚的避障代理。
    ///
    /// 避障盒是子物件上的 SwimObstacle（石頭一個、沉木每個枝段一個），跟著這個物件移動、旋轉、縮放，
    /// 所以魚不會繞開沉木枝段之間的空隙；同一個盒子也是流場的衰減體（AQ-65）。放置規則（貼合、埋入、傾斜與縮放上限）集中在 <see cref="Place"/>。
    /// 不含 UI；造景模式的互動在後續 issue 呼叫這裡的 API。
    /// </summary>
    // ExecuteAlways：編輯模式建立的造景物也要登記到 Active（筆刷避開、存檔都會用到）。
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class HardscapeObject : MonoBehaviour
    {
        /// <summary>疊在其他造景物上時只沉入這個比例，避免插進下面的物件。</summary>
        public const float StackedBuryFraction = 0.03f;

        private const string ObstaclePrefix = "Obstacle_";
        private static readonly RaycastHit[] hits = new RaycastHit[32];
        private static readonly List<HardscapeObject> active = new List<HardscapeObject>();

        [Tooltip("穩定的識別碼（AQ-75）：附生水草以此記錄附著對象；復原、存讀檔重建時沿用")]
        [SerializeField] private int id;
        [SerializeField] private HardscapeProfile profile;
        [SerializeField] private float scale = 1f;
        [SerializeField] private float yaw;
        [SerializeField] private Vector2 tilt;
        [SerializeField] private Vector3 contactPoint;
        [SerializeField] private bool onSubstrate = true;

        public int Id => id;
        public HardscapeProfile Profile => profile;
        public float Scale => scale;
        public float Yaw => yaw;
        /// <summary>傾斜（x = 繞 X 軸、y = 繞 Z 軸，度）。</summary>
        public Vector2 Tilt => tilt;
        /// <summary>未縮放的網格高度（公尺）。</summary>
        public float MeshHeight => profile != null && profile.Mesh != null ? profile.Mesh.bounds.size.y : 0f;
        public static IReadOnlyList<HardscapeObject> Active => active;
        /// <summary>最近一次放置時的接觸點與表面種類；旋轉、縮放時以此重新放置。</summary>
        public Vector3 ContactPoint => contactPoint;
        public bool OnSubstrate => onSubstrate;
        public HardscapePose Pose => new HardscapePose(contactPoint, onSubstrate, yaw, tilt, scale);

        /// <summary>
        /// 建立造景物：網格、碰撞與避障代理。school 為 null 時使用場景中的 FishSchool。
        /// id 為 0 時自動取一個未使用的識別碼；重建既有物件（復原、讀檔）時傳入原本的識別碼。
        /// </summary>
        public static HardscapeObject Create(HardscapeProfile profile, FishSchool school, Transform parent = null, int id = 0)
        {
            var go = new GameObject(profile != null ? profile.name : "Hardscape");
            if (parent != null) go.transform.SetParent(parent, false);
            var hardscape = go.AddComponent<HardscapeObject>();
            if (id != 0) hardscape.id = id;
            hardscape.EnsureUniqueId();
            hardscape.Configure(profile, school);
            return hardscape;
        }

        /// <summary>識別碼為 0 或與其他啟用中的造景物重複時，改用目前最大值 + 1。</summary>
        private void EnsureUniqueId()
        {
            var max = 0;
            var duplicate = false;
            foreach (var other in active)
            {
                if (other == null || other == this) continue;
                max = Mathf.Max(max, other.id);
                if (other.id == id) duplicate = true;
            }
            if (id <= 0 || duplicate) id = max + 1;
        }

        /// <summary>把附著在這個物件上的水草移到目前的姿態（AQ-75）。姿態改變時自動呼叫；外部重新加入附生水草後也可呼叫。</summary>
        public void SyncAttachedPlants() => PlantField.MoveHosted(id, transform.localToWorldMatrix);

        /// <summary>所有啟用中的造景物各呼叫一次 <see cref="SyncAttachedPlants"/>。</summary>
        public static void SyncAllAttachedPlants()
        {
            foreach (var item in active) if (item != null) item.SyncAttachedPlants();
        }

        /// <summary>依 Profile 重建網格、碰撞與避障子物件。</summary>
        public void Configure(HardscapeProfile hardscapeProfile, FishSchool school)
        {
            profile = hardscapeProfile;
            if (profile == null) return;
            var filter = GetOrAdd<MeshFilter>();
            filter.sharedMesh = profile.Mesh;
            GetOrAdd<MeshRenderer>().sharedMaterial = profile.Material;
            var meshCollider = GetOrAdd<MeshCollider>();
            meshCollider.sharedMesh = null;
            meshCollider.sharedMesh = profile.Mesh;

            for (var i = transform.childCount - 1; i >= 0; i--)
            {
                var child = transform.GetChild(i);
                if (!child.name.StartsWith(ObstaclePrefix)) continue;
                if (Application.isPlaying) Destroy(child.gameObject); else DestroyImmediate(child.gameObject);
            }
            if (school == null) school = FishSchool.Active;
            var boxes = profile.ObstacleBoxes;
            for (var i = 0; i < boxes.Length; i++)
            {
                var child = new GameObject(ObstaclePrefix + i);
                child.transform.SetParent(transform, false);
                child.transform.localPosition = boxes[i].center;
                child.transform.localRotation = boxes[i].rotation;
                child.AddComponent<SwimObstacle>().ConfigureBox(school, Vector3.zero, boxes[i].halfSize * 2f);
                // 同一個盒子也是流場的衰減體（AQ-65）：擋住水流，後方形成遮蔽區。
                child.AddComponent<WaterFlowObstacle>().Configure(Vector3.zero, boxes[i].halfSize * 2f);
            }
            ApplyTransformScale();
        }

        /// <summary>
        /// 放在接觸點上：縮放夾在 Profile 的範圍、傾斜夾在最大傾斜角內，
        /// 底部中心對齊接觸點後往下沉 —— 放在底砂上沉入 Profile 的埋入比例，疊在造景物上只沉一點點。
        /// 不對齊表面法線（石頭斜躺在坡上會很假）。回傳實際採用的縮放。
        /// </summary>
        public float Place(Vector3 contact, bool placedOnSubstrate, float yawDegrees, Vector2 tiltDegrees, float requestedScale)
        {
            if (profile == null) return scale;
            contactPoint = contact;
            onSubstrate = placedOnSubstrate;
            scale = Mathf.Clamp(requestedScale, profile.ScaleRange.x, profile.ScaleRange.y);
            yaw = yawDegrees;
            tilt = ClampTilt(tiltDegrees, profile.MaxTilt);
            transform.rotation = Quaternion.Euler(tilt.x, yaw, tilt.y);
            ApplyTransformScale();
            var bury = onSubstrate ? profile.BuryFraction : StackedBuryFraction;
            transform.position = contact - Vector3.up * (bury * MeshHeight * scale);
            Physics.SyncTransforms();
            SyncAttachedPlants();
            return scale;
        }

        /// <summary>套用完整姿態（接觸點、表面種類、yaw、傾斜、縮放）。</summary>
        public void Apply(HardscapePose pose) => Place(pose.Contact, pose.OnSubstrate, pose.Yaw, pose.Tilt, pose.Scale);

        /// <summary>保持接觸點，只改變 yaw、傾斜與縮放。</summary>
        public void Repose(float yawDegrees, Vector2 tiltDegrees, float requestedScale) =>
            Place(contactPoint, onSubstrate, yawDegrees, tiltDegrees, requestedScale);

        /// <summary>選取或預覽時的邊緣光（0 = 無）與色調；以 MaterialPropertyBlock 設定，不改動共用材質。</summary>
        public void SetHighlight(float amount, Color rim, Color tint)
        {
            var renderer = GetComponent<MeshRenderer>();
            if (renderer == null) return;
            highlightBlock ??= new MaterialPropertyBlock();
            renderer.GetPropertyBlock(highlightBlock);
            highlightBlock.SetFloat(HighlightId, amount);
            highlightBlock.SetColor(HighlightColorId, rim);
            highlightBlock.SetColor(TintId, tint);
            renderer.SetPropertyBlock(highlightBlock);
        }

        /// <summary>預覽物件：關閉碰撞、魚的避障與流場衰減，只留外觀。</summary>
        public void MakePreview()
        {
            var meshCollider = GetComponent<MeshCollider>();
            if (meshCollider != null) meshCollider.enabled = false;
            foreach (var obstacle in GetComponentsInChildren<SwimObstacle>()) obstacle.enabled = false;
            foreach (var flow in GetComponentsInChildren<WaterFlowObstacle>()) flow.enabled = false;
            var renderer = GetComponent<MeshRenderer>();
            if (renderer != null) renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        private static readonly int HighlightId = Shader.PropertyToID("_Highlight");
        private static readonly int HighlightColorId = Shader.PropertyToID("_HighlightColor");
        private static readonly int TintId = Shader.PropertyToID("_Tint");
        private MaterialPropertyBlock highlightBlock;

        /// <summary>傾斜向量的長度（度）不超過上限，方向保留。</summary>
        public static Vector2 ClampTilt(Vector2 tiltDegrees, float maxTilt) =>
            tiltDegrees.magnitude > maxTilt ? tiltDegrees.normalized * maxTilt : tiltDegrees;

        /// <summary>
        /// 找出射線打到的第一個可放置表面（底砂或造景物），忽略其他碰撞體與 ignore 本身。
        /// surfaceIsSubstrate 表示打到的是底砂；打到造景物時 hitObject 為該物件。
        /// </summary>
        public static bool Raycast(Ray ray, float maxDistance, HardscapeObject ignore, out RaycastHit hit,
            out bool surfaceIsSubstrate, out HardscapeObject hitObject)
        {
            hit = default;
            surfaceIsSubstrate = false;
            hitObject = null;
            var count = Physics.RaycastNonAlloc(ray, hits, maxDistance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            var best = float.PositiveInfinity;
            for (var i = 0; i < count; i++)
            {
                var candidate = hits[i];
                if (candidate.distance >= best) continue;
                var hardscape = candidate.collider.GetComponent<HardscapeObject>();
                var substrate = hardscape == null ? candidate.collider.GetComponent<SubstrateHeightfield>() : null;
                if (hardscape == null && substrate == null) continue;
                if (hardscape != null && hardscape == ignore) continue;
                best = candidate.distance;
                hit = candidate;
                surfaceIsSubstrate = substrate != null;
                hitObject = hardscape;
            }
            return best < float.PositiveInfinity;
        }

        /// <summary>在 XZ 平面上的大致佔地半徑（公尺，含縮放），供水草避開與覆蓋判斷。</summary>
        public float FootprintRadius
        {
            get
            {
                if (profile == null || profile.Mesh == null) return 0f;
                var extents = profile.Mesh.bounds.extents;
                return Mathf.Max(extents.x, extents.z) * scale;
            }
        }

        private void OnEnable()
        {
            if (!active.Contains(this)) active.Add(this);
            EnsureUniqueId();
        }

        private void OnDisable() => active.Remove(this);

        private void ApplyTransformScale() => transform.localScale = Vector3.one * scale;

        private T GetOrAdd<T>() where T : Component
        {
            var component = GetComponent<T>();
            return component != null ? component : gameObject.AddComponent<T>();
        }
    }
}
