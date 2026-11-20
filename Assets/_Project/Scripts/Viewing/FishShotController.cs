using Aquarium.Fish;
using Aquarium.Plants;
using Aquarium.Tank;
using Unity.Cinemachine;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Aquarium.Viewing
{
    /// <summary>
    /// 拍攝單條魚的觀賞模式（AQ-79 微距、AQ-80 跟拍）：挑選目標魚、擺放攝影機、自動對焦。
    ///
    /// 攝影機一律在前玻璃外，像攝影師隔著玻璃拍攝：位置由這裡計算並平滑追蹤，寫到 CinemachineCamera 的 Transform；
    /// 對準交給同一台相機上的 CinemachineRotationComposer（LookAt = 目標魚），構圖與阻尼由 Cinemachine 處理，
    /// 模式之間的過渡仍由 Brain 負責。
    ///
    /// 目標：優先挑靠近前玻璃、沒有躲在水草冠層下的魚；按 F 換下一條，目標游到後景太深（超過最遠拍攝距離）時自動換。
    /// 微距模式時以攝影機到魚的距離平滑設定景深的對焦距離（模擬對焦馬達）。
    /// 跟拍：攝影機沿玻璃跟著魚左右上下移動，維持固定的拍攝距離，並依魚的速度往前多帶一點（前導），
    /// 限制在缸寬與水深範圍內；魚游到後景時攝影機往後拉，不會穿進玻璃。
    /// 在魚群的 LateUpdate（魚的位置寫回 Transform）之後執行。
    /// </summary>
    [DefaultExecutionOrder(10)]
    [DisallowMultipleComponent]
    public sealed class FishShotController : MonoBehaviour
    {
        [SerializeField] private AquariumCameraRig rig;
        [SerializeField] private FishSchool school;
        [SerializeField] private SwimBounds tank;
        [SerializeField] private ShowcaseGrading grading;
        [Tooltip("水草清單：挑目標時避開躲在冠層下的魚；可不指定")]
        [SerializeField] private PlantField plants;
        [SerializeField] private InputActionAsset actions;

        [Header("微距")]
        [Tooltip("預設關閉以保持魚體清晰；需要淺景深時再開啟")]
        [SerializeField] private bool macroDepthOfField;
        public bool MacroDepthOfField => macroDepthOfField;
        [Tooltip("攝影機到魚的理想距離（公尺）")]
        [Min(0.05f)] [SerializeField] private float macroDistance = 0.24f;
        [Tooltip("攝影機與前玻璃至少保持的距離（公尺）")]
        [Min(0.005f)] [SerializeField] private float glassStandoff = 0.03f;
        [Tooltip("目標魚離攝影機超過這個距離就自動換一條（公尺）")]
        [Min(0.1f)] [SerializeField] private float macroMaxDistance = 0.42f;
        [Tooltip("攝影機追蹤的平滑時間（秒）")]
        [Min(0.01f)] [SerializeField] private float macroSmoothTime = 0.45f;

        [Header("跟拍")]
        [Tooltip("攝影機到魚的拍攝距離（公尺）")]
        [Min(0.1f)] [SerializeField] private float followDistance = 0.5f;
        [Tooltip("攝影機追蹤的平滑時間（秒）；越大越像手持跟拍的延遲")]
        [Min(0.01f)] [SerializeField] private float followSmoothTime = 0.8f;
        [Tooltip("依魚的速度往前多帶的時間（秒）")]
        [Min(0f)] [SerializeField] private float followLead = 0.6f;
        [Tooltip("攝影機左右移動時與缸側邊保持的距離（公尺）")]
        [Min(0f)] [SerializeField] private float followEdgeInset = 0.2f;

        [Header("對焦")]
        // URP Bokeh 的最大模糊量 ∝ (焦距 / 光圈) × 焦距 / (對焦距離 − 焦距)：在 25 cm 對焦時，
        // 100 mm f/4 約 17（整張全糊）、35 mm f/5.6 約 1.0、24 mm f/8 約 0.3（背景幾乎不糊），取 28 mm f/6.3 約 0.56。
        [Tooltip("光圈 f 值（渲染用，與實際微距鏡頭的數值不同）")]
        [Range(1f, 16f)] [SerializeField] private float aperture = 6.3f;
        [Tooltip("焦距（mm），與光圈一起決定景深的淺度")]
        [Range(10f, 200f)] [SerializeField] private float focalLength = 28f;
        [Tooltip("對焦距離追上實際距離的平滑時間（秒）")]
        [Min(0.01f)] [SerializeField] private float focusSmoothTime = 0.08f;

        [Header("自動換目標")]
        [Tooltip("目標失效（太深或被水草擋住）持續這麼久才換")]
        [Min(0f)] [SerializeField] private float retargetDelay = 1.5f;

        private Transform target;
        private Vector3 macroVelocity;
        private Vector3 followVelocity;
        private Vector3 targetVelocity;
        private Vector3 lastTargetPosition;
        private bool followInitialized;
        private float focusDistance = 0.3f;
        private float focusVelocity;
        private float invalidTime;
        private bool macroInitialized;
        private InputAction nextAction;

        public Transform Target => target;
        public float CurrentFocusDistance => focusDistance;

        public void Configure(AquariumCameraRig cameraRig, FishSchool fishSchool, SwimBounds swimBounds, ShowcaseGrading showcaseGrading,
            PlantField plantField, InputActionAsset inputActions)
        {
            rig = cameraRig;
            school = fishSchool;
            tank = swimBounds;
            grading = showcaseGrading;
            plants = plantField;
            actions = inputActions;
        }

        private void OnEnable()
        {
            var map = actions != null ? actions.FindActionMap("Viewing") : null;
            nextAction = map?.FindAction("NextTarget");
            if (nextAction != null) nextAction.performed += OnNext;
            if (rig != null) rig.ModeChanged += OnModeChanged;
        }

        private void OnDisable()
        {
            if (nextAction != null) nextAction.performed -= OnNext;
            nextAction = null;
            if (rig != null) rig.ModeChanged -= OnModeChanged;
            if (grading != null) grading.SetDepthOfField(false, focusDistance, aperture, focalLength);
        }

        private void OnNext(InputAction.CallbackContext context) => NextTarget();

        private void OnModeChanged(ViewMode mode)
        {
            // 切進模式時從目前的目標重新開始追蹤，不從上次離開的位置滑過來（Brain 的過渡負責平滑）。
            if (mode == ViewMode.Macro) macroInitialized = false;
            if (mode == ViewMode.Follow) followInitialized = false;
        }

        private void LateUpdate() => Tick(Time.deltaTime);

        /// <summary>推進一步；驗證以固定步長直接呼叫。</summary>
        public void Tick(float deltaTime)
        {
            if (rig == null || school == null || tank == null || deltaTime <= 0f) return;
            if (target == null || !target.gameObject.activeInHierarchy) target = PickBest(null);
            if (target == null) return;

            var macro = rig.CameraFor(ViewMode.Macro);
            var glassZ = tank.WorldBounds.min.z;
            var fish = target.position;
            var distance = Vector3.Distance(macro != null ? macro.transform.position : fish, fish);
            // 目標游到後景太深、躲進水草或被前方的水草擋住：持續一段時間後換一條。
            invalidTime = distance > macroMaxDistance || Hidden(fish) || Occluded(fish, glassZ) ? invalidTime + deltaTime : 0f;
            if (invalidTime > retargetDelay)
            {
                invalidTime = 0f;
                var next = PickBest(target);
                if (next != null) target = next;
                fish = target.position;
            }

            if (macro != null)
            {
                if (macro.LookAt != target) macro.LookAt = target;
                var desired = MacroPosition(fish, glassZ);
                if (!macroInitialized)
                {
                    macro.transform.position = desired;
                    macroVelocity = Vector3.zero;
                    macroInitialized = true;
                }
                else macro.transform.position = Vector3.SmoothDamp(macro.transform.position, desired, ref macroVelocity, macroSmoothTime,
                    Mathf.Infinity, deltaTime);
                macro.transform.position = KeepOutsideGlass(macro.transform.position, glassZ);
            }

            // 魚的速度（平滑過的），給跟拍的前導用；換目標時歸零。
            if (lastTargetPosition == Vector3.zero || (fish - lastTargetPosition).sqrMagnitude > 0.01f) targetVelocity = Vector3.zero;
            else targetVelocity = Vector3.Lerp(targetVelocity, (fish - lastTargetPosition) / deltaTime, 1f - Mathf.Exp(-deltaTime / 0.25f));
            lastTargetPosition = fish;

            var follow = rig.CameraFor(ViewMode.Follow);
            if (follow != null)
            {
                if (follow.LookAt != target) follow.LookAt = target;
                var desired = FollowPosition(fish + targetVelocity * followLead, glassZ);
                if (!followInitialized)
                {
                    follow.transform.position = desired;
                    followVelocity = Vector3.zero;
                    followInitialized = true;
                }
                else follow.transform.position = Vector3.SmoothDamp(follow.transform.position, desired, ref followVelocity, followSmoothTime,
                    Mathf.Infinity, deltaTime);
                follow.transform.position = KeepOutsideGlass(follow.transform.position, glassZ);
            }

            // 自動對焦：只有微距模式開景深。
            var inMacro = rig.Mode == ViewMode.Macro;
            if (grading != null && macro != null)
            {
                var actual = Vector3.Distance(macro.transform.position, fish);
                focusDistance = Mathf.SmoothDamp(focusDistance, actual, ref focusVelocity, focusSmoothTime, Mathf.Infinity, deltaTime);
                grading.SetDepthOfField(inMacro && macroDepthOfField, focusDistance, aperture, focalLength);
            }
        }

        /// <summary>微距的攝影機位置：與魚同高、正對魚，距離為理想距離，但不進入前玻璃。</summary>
        private Vector3 MacroPosition(Vector3 fish, float glassZ) =>
            KeepOutsideGlass(new Vector3(fish.x, fish.y, fish.z - macroDistance), glassZ);

        /// <summary>
        /// 跟拍的攝影機位置：x 跟著魚但不超出缸寬（兩側內縮），y 限制在水深範圍內，
        /// z 維持拍攝距離，魚在後景時往後拉，一律在前玻璃外。
        /// </summary>
        private Vector3 FollowPosition(Vector3 aim, float glassZ)
        {
            var bounds = tank.WorldBounds;
            var x = Mathf.Clamp(aim.x, bounds.min.x + followEdgeInset, bounds.max.x - followEdgeInset);
            var y = Mathf.Clamp(aim.y, bounds.min.y + 0.05f, bounds.max.y - 0.03f);
            return KeepOutsideGlass(new Vector3(x, y, aim.z - followDistance), glassZ);
        }

        private Vector3 KeepOutsideGlass(Vector3 position, float glassZ)
        {
            position.z = Mathf.Min(position.z, glassZ - glassStandoff);
            return position;
        }

        private readonly System.Collections.Generic.List<(float score, Transform fish)> ranking =
            new System.Collections.Generic.List<(float, Transform)>();

        /// <summary>換下一條：依得分排序，取目前目標的下一名（到最後一名後回到第一名），連按可以輪過所有魚。</summary>
        public void NextTarget()
        {
            if (school == null || tank == null) return;
            ranking.Clear();
            for (var i = 0; i < school.Count; i++)
            {
                var fish = school.FishAt(i);
                if (fish != null && fish.gameObject.activeInHierarchy) ranking.Add((Score(fish.position), fish));
            }
            if (ranking.Count == 0) return;
            ranking.Sort((a, b) => b.score.CompareTo(a.score));
            var index = ranking.FindIndex(entry => entry.fish == target);
            target = ranking[(index + 1) % ranking.Count].fish;
            invalidTime = 0f;
        }

        /// <summary>指定目標（驗證用）。</summary>
        public void SetTarget(Transform fish)
        {
            target = fish;
            invalidTime = 0f;
            macroInitialized = false;
            followInitialized = false;
            lastTargetPosition = Vector3.zero;
        }

        /// <summary>
        /// 得分最高的魚（排除 exclude）：越靠近前玻璃越好、越接近缸寬中央越好，躲在水草冠層下的大幅扣分。
        /// </summary>
        private Transform PickBest(Transform exclude)
        {
            Transform best = null;
            var bestScore = float.NegativeInfinity;
            for (var i = 0; i < school.Count; i++)
            {
                var fish = school.FishAt(i);
                if (fish == null || fish == exclude || !fish.gameObject.activeInHierarchy) continue;
                var score = Score(fish.position);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = fish;
                }
            }
            return best;
        }

        private float Score(Vector3 p)
        {
            var bounds = tank.WorldBounds;
            var depth = (p.z - bounds.min.z) / Mathf.Max(bounds.size.z, 1e-3f);
            var side = Mathf.Abs(p.x - bounds.center.x) / Mathf.Max(bounds.extents.x, 1e-3f);
            return -depth * 2f - side * 0.5f - (Hidden(p) || Occluded(p, bounds.min.z) ? 3f : 0f);
        }

        /// <summary>從前玻璃往魚的視線（同高度、沿 Z）上，是否有茂密水草在冠層以下擋住（取樣 6 點，不含魚本身附近 2 cm）。</summary>
        private bool Occluded(Vector3 position, float glassZ)
        {
            if (plants == null) return false;
            var cover = plants.CreateCoverSampler();
            if (!cover.Valid) return false;
            var span = position.z - 0.02f - glassZ;
            if (span <= 0f) return false;
            for (var i = 0; i < 6; i++)
            {
                var z = glassZ + span * (i + 0.5f) / 6f;
                var sample = cover.Sample(new float2(position.x, z));
                if (sample.x >= 0.35f && position.y < sample.y) return true;
            }
            return false;
        }

        /// <summary>魚是否在茂密水草的冠層下（密度 ≥ 0.4）。</summary>
        private bool Hidden(Vector3 position)
        {
            if (plants == null) return false;
            var cover = plants.CreateCoverSampler();
            if (!cover.Valid) return false;
            var sample = cover.Sample(new float2(position.x, position.z));
            return sample.x >= 0.4f && position.y < sample.y;
        }
    }
}
