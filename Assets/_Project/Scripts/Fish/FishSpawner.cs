using UnityEngine;

namespace Aquarium.Fish
{
    /// <summary>
    /// 執行期放入與移出魚（AQ-118）。放入時從水面附近、避開造景物的位置入缸，並在入缸處發出輕微受驚，
    /// 新來的魚先往下竄、附近的魚稍微讓開，之後由 FishSchool 的導航接手融入魚群。
    /// 物件的組成與 Build 場景時相同：物種有自己的模型就用，否則用共用的 Fish_Basic。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class FishSpawner : MonoBehaviour
    {
        [SerializeField] private FishSchool school;
        [Tooltip("物種沒有自己的模型時使用的共用網格與材質（Fish_Basic）")]
        [SerializeField] private Mesh fallbackMesh;
        [SerializeField] private Material fallbackMaterial;
        [Tooltip("入缸點在水面下多深（公尺）；另外至少保留物種的上方留白")]
        [Min(0f)] [SerializeField] private float entryDepth = 0.03f;
        [Tooltip("入缸時在入缸點發出的受驚強度")]
        [Range(0f, 1f)] [SerializeField] private float entryStartle = 0.6f;
        [Tooltip("入缸受驚的範圍（公尺）")]
        [Min(0.01f)] [SerializeField] private float entryStartleRadius = 0.08f;
        [Tooltip("起始的亂數種子；每放一條魚遞增，同樣的操作順序結果一致")]
        [SerializeField] private int seed = 8800;

        private System.Random random;
        private int spawned;

        public FishSchool School => school;

        public void Configure(FishSchool fishSchool, Mesh mesh, Material material)
        {
            school = fishSchool;
            fallbackMesh = mesh;
            fallbackMaterial = material;
        }

        private void OnEnable()
        {
            if (school == null) school = FishSchool.Active;
        }

        /// <summary>缸中這個物種的條數。逐條查 FishSchool，不配置記憶體。</summary>
        public int CountOf(FishProfile profile)
        {
            if (school == null || profile == null) return 0;
            var n = 0;
            for (var i = 0; i < school.Count; i++)
            {
                var fish = school.FishAt(i);
                if (fish != null && fish.TryGetComponent<FishMotor>(out var motor) && motor.Profile == profile) n++;
            }
            return n;
        }

        /// <summary>從水面附近放入一條魚；回傳新的魚，沒有 FishSchool 或物種時回傳 null。</summary>
        public FishAgent Release(FishProfile profile)
        {
            if (school == null || school.SwimBounds == null || profile == null) return null;
            random ??= new System.Random(seed);
            var position = EntryPoint(profile);
            var heading = Quaternion.Euler(0f, (float)random.NextDouble() * 360f, 0f);
            var agent = Spawn(profile, position, heading, seed + spawned * 137);
            // 受驚源放在魚正上方的水面：新來的魚往下竄，附近的魚往旁邊讓開。
            if (agent != null && entryStartle > 0f)
                school.EmitStartle(position + Vector3.up * Mathf.Max(entryDepth, profile.BodyLength), entryStartleRadius, entryStartle);
            return agent;
        }

        /// <summary>在指定位置建立一條魚並登記到 FishSchool（讀檔也走這裡）。</summary>
        public FishAgent Spawn(FishProfile profile, Vector3 position, Quaternion rotation, int fishSeed)
        {
            if (school == null || profile == null) return null;
            var ownModel = profile.Mesh != null && profile.Material != null;
            var mesh = ownModel ? profile.Mesh : fallbackMesh;
            var material = ownModel ? profile.Material : fallbackMaterial;
            if (mesh == null || material == null)
            {
                Debug.LogWarning($"[AQ-118] {profile.name} 沒有網格或材質，無法放入。", this);
                return null;
            }
            spawned++;
            var fish = new GameObject($"{profile.name.Replace("FishProfile_", "")}_{spawned:000}");
            fish.SetActive(false);
            fish.transform.SetParent(school.transform, false);
            fish.transform.SetPositionAndRotation(position, rotation);
            fish.AddComponent<MeshFilter>().sharedMesh = mesh;
            fish.AddComponent<MeshRenderer>().sharedMaterial = material;
            fish.AddComponent<FishMotor>().Configure(profile, fishSeed, false);
            // Configure 必須在啟用之前完成，FishAgent 在 OnEnable 才向 School 註冊。
            var agent = fish.AddComponent<FishAgent>();
            agent.Configure(school, fishSeed);
            fish.SetActive(true);
            // Play 中 FishAgent.OnEnable 已登記；編輯模式（驗證）不會呼叫 OnEnable，這裡補上。
            if (!agent.IsRegistered) school.Register(agent);
            return agent;
        }

        /// <summary>移出一條這個物種的魚（最後放入的優先）；沒有時回傳 false。</summary>
        public bool Remove(FishProfile profile)
        {
            if (school == null || profile == null) return false;
            for (var i = school.Count - 1; i >= 0; i--)
            {
                var fish = school.FishAt(i);
                if (fish == null || !fish.TryGetComponent<FishMotor>(out var motor) || motor.Profile != profile) continue;
                // 立即註銷，其他魚的槽位在同一幀就已重排；之後 FishAgent.OnDisable 再註銷一次不會有作用。
                if (fish.TryGetComponent<FishAgent>(out var agent)) school.Unregister(agent);
                fish.gameObject.SetActive(false);
                if (Application.isPlaying) Destroy(fish.gameObject);
                else DestroyImmediate(fish.gameObject);
                return true;
            }
            return false;
        }

        /// <summary>移出缸中所有的魚（讀檔前用，AQ-116）；回傳移出的條數。</summary>
        public int RemoveAll()
        {
            if (school == null) return 0;
            var removed = 0;
            while (school.Count > 0)
            {
                var fish = school.FishAt(school.Count - 1);
                if (fish == null) break;
                if (fish.TryGetComponent<FishAgent>(out var agent)) school.Unregister(agent);
                fish.gameObject.SetActive(false);
                if (Application.isPlaying) Destroy(fish.gameObject);
                else DestroyImmediate(fish.gameObject);
                removed++;
            }
            return removed;
        }

        /// <summary>
        /// 入缸點：缸內水平中央 70% 的範圍、水面下 entryDepth 處，挑離造景物（FishSchool 登記的障礙物）最遠
        /// 的候選，超過留白就直接採用。
        /// </summary>
        private Vector3 EntryPoint(FishProfile profile)
        {
            var world = school.SwimBounds.WorldBounds;
            var clearance = Mathf.Max(profile.BodyLength * 1.1f, profile.BodyLength * .9f + profile.WaveAmplitude + profile.MaxTurnBend) + .015f;
            var y = world.max.y - Mathf.Max(entryDepth, profile.BodyLength);
            var best = new Vector3(world.center.x, y, world.center.z);
            var bestScore = float.NegativeInfinity;
            for (var attempt = 0; attempt < 32; attempt++)
            {
                var candidate = new Vector3(
                    world.center.x + (float)(random.NextDouble() * 2 - 1) * world.extents.x * 0.7f, y,
                    world.center.z + (float)(random.NextDouble() * 2 - 1) * world.extents.z * 0.7f);
                var score = float.PositiveInfinity;
                for (var i = 0; i < school.ObstacleCount; i++)
                {
                    var obstacle = school.ObstacleAt(i);
                    if (obstacle != null) score = Mathf.Min(score, obstacle.Bake().Distance(candidate, out _) - clearance);
                }
                if (score > bestScore) { bestScore = score; best = candidate; }
                if (score >= 0f) break;
            }
            return best;
        }
    }
}
