using Aquarium.Fish;
using Aquarium.Tank;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace Aquarium.Plants
{
    /// <summary>
    /// 魚游過時推開水草（AQ-74）：每幀把魚群的位置、方向、速度交給 FishPush.compute，
    /// 更新涵蓋水域的 3D 擾動貼圖（ping-pong，推開後依恢復時間指數衰減），並設成全域貼圖；
    /// Plant.shader 的所有 pass 以葉片的靜止位置取樣，轉成繞根部的額外彎曲（見 FishPush.hlsl）。
    ///
    /// 在魚群的 LateUpdate（取回 Job 結果）之後執行。停用時把全域強度設為 0，水草回到只受水流擺動。
    /// </summary>
    [DefaultExecutionOrder(100)]
    [DisallowMultipleComponent]
    public sealed class PlantFishPush : MonoBehaviour
    {
        public const int MaxFish = 256;

        [SerializeField] private ComputeShader shader;
        [SerializeField] private FishSchool school;
        [Tooltip("擾動場涵蓋的水域；未指定時用魚群的 SwimBounds")]
        [SerializeField] private SwimBounds bounds;
        [Tooltip("水域外擴的距離（公尺），涵蓋底砂上的水草根部")]
        [Min(0f)] [SerializeField] private float margin = 0.05f;
        [Tooltip("貼圖解析度（格數）")]
        [SerializeField] private Vector3Int resolution = new Vector3Int(64, 32, 32);

        [Header("推開")]
        [Tooltip("推力最強時葉片繞根部額外彎曲的角度（度）")]
        [Range(0f, 70f)] [SerializeField] private float maxBendDegrees = 26f;
        [Tooltip("推力影響半徑，以體長倍數表示（從魚身中線量起）")]
        [Min(0.05f)] [SerializeField] private float radiusBodyLengths = 0.9f;
        [Tooltip("達到這個速度時推力最強（m/s）；靜止的魚保有 35% 的推力")]
        [Min(0.005f)] [SerializeField] private float referenceSpeed = 0.08f;
        [Tooltip("推力中順著游動方向的比例（葉片被魚帶著走）")]
        [Range(0f, 1f)] [SerializeField] private float dragAlong = 0.3f;
        [Tooltip("葉片被推開後回到原位的時間常數（秒）")]
        [Min(0.02f)] [SerializeField] private float recoverySeconds = 0.5f;

        private static readonly int PreviousId = Shader.PropertyToID("_Previous");
        private static readonly int ResultId = Shader.PropertyToID("_Result");
        private static readonly int PositionLengthId = Shader.PropertyToID("_FishPositionLength");
        private static readonly int ForwardSpeedId = Shader.PropertyToID("_FishForwardSpeed");
        private static readonly int FishCountId = Shader.PropertyToID("_FishCount");
        private static readonly int GridSizeId = Shader.PropertyToID("_GridSize");
        private static readonly int GridMinId = Shader.PropertyToID("_GridMin");
        private static readonly int GridCellSizeId = Shader.PropertyToID("_GridCellSize");
        private static readonly int PushParamsId = Shader.PropertyToID("_PushParams");
        private static readonly int GlobalTextureId = Shader.PropertyToID("_AquaFishPush");
        private static readonly int GlobalMinId = Shader.PropertyToID("_AquaFishPushMin");
        private static readonly int GlobalSizeId = Shader.PropertyToID("_AquaFishPushSize");

        private RenderTexture previous, current;
        private ComputeBuffer positionBuffer, motionBuffer;
        private NativeArray<float4> positionData, motionData;
        private readonly int[] gridSize = new int[4];
        private int kernel = -1;
        private Bounds area;

        /// <summary>擾動場涵蓋的世界範圍。</summary>
        public Bounds Area => area;

        public void Configure(ComputeShader computeShader, FishSchool fishSchool, SwimBounds swimBounds = null)
        {
            shader = computeShader;
            school = fishSchool;
            bounds = swimBounds;
        }

        private void OnDisable()
        {
            Shader.SetGlobalVector(GlobalMinId, Vector4.zero);
            ReleaseResources();
        }

        private void OnDestroy() => ReleaseResources();

        private void LateUpdate()
        {
            if (school == null) school = FishSchool.Active;
            if (school == null || shader == null || !EnsureResources()) return;
            var count = school.WriteBodies(positionData, motionData);
            Step(Time.deltaTime, count);
        }

        /// <summary>以 positionData／motionData 的前 count 條魚推進一步；驗證可先 <see cref="SetBodies"/> 再呼叫。</summary>
        public void Step(float deltaTime, int count)
        {
            if (!EnsureResources()) return;
            count = Mathf.Clamp(count, 0, MaxFish);
            if (count > 0)
            {
                positionBuffer.SetData(positionData, 0, 0, count);
                motionBuffer.SetData(motionData, 0, 0, count);
            }
            var cellSize = new Vector3(area.size.x / resolution.x, area.size.y / resolution.y, area.size.z / resolution.z);
            shader.SetTexture(kernel, PreviousId, previous);
            shader.SetTexture(kernel, ResultId, current);
            shader.SetBuffer(kernel, PositionLengthId, positionBuffer);
            shader.SetBuffer(kernel, ForwardSpeedId, motionBuffer);
            shader.SetInt(FishCountId, count);
            gridSize[0] = resolution.x;
            gridSize[1] = resolution.y;
            gridSize[2] = resolution.z;
            shader.SetInts(GridSizeId, gridSize);
            shader.SetVector(GridMinId, area.min);
            shader.SetVector(GridCellSizeId, cellSize);
            var decay = Mathf.Exp(-Mathf.Max(0f, deltaTime) / recoverySeconds);
            shader.SetVector(PushParamsId, new Vector4(decay, radiusBodyLengths, referenceSpeed, dragAlong));
            shader.Dispatch(kernel, (resolution.x + 3) / 4, (resolution.y + 3) / 4, (resolution.z + 3) / 4);

            // 這一幀的結果成為下一幀的「上一幀」。
            (previous, current) = (current, previous);
            Shader.SetGlobalTexture(GlobalTextureId, previous);
            Shader.SetGlobalVector(GlobalMinId, new Vector4(area.min.x, area.min.y, area.min.z, maxBendDegrees * Mathf.Deg2Rad));
            Shader.SetGlobalVector(GlobalSizeId, area.size);
        }

        /// <summary>驗證用：直接指定魚的資料（最多 <see cref="MaxFish"/> 條），回傳實際寫入的條數。</summary>
        public int SetBodies(Vector4[] positionLength, Vector4[] forwardSpeed)
        {
            if (!EnsureResources()) return 0;
            var n = Mathf.Min(MaxFish, Mathf.Min(positionLength.Length, forwardSpeed.Length));
            for (var i = 0; i < n; i++)
            {
                positionData[i] = positionLength[i];
                motionData[i] = forwardSpeed[i];
            }
            return n;
        }

        /// <summary>最近一次 <see cref="Step"/> 的結果（交換後的 previous，也就是全域貼圖），驗證讀回用。</summary>
        public RenderTexture Latest => previous;

        private bool EnsureResources()
        {
            if (shader == null) return false;
            if (kernel < 0) kernel = shader.FindKernel("UpdatePush");
            var swim = bounds != null ? bounds : school != null ? school.SwimBounds : null;
            if (swim != null)
            {
                area = swim.WorldBounds;
                area.Expand(margin * 2f);
            }
            if (area.size.sqrMagnitude <= 0f) return false;
            if (previous == null || previous.width != resolution.x || previous.height != resolution.y || previous.volumeDepth != resolution.z)
            {
                ReleaseResources();
                previous = CreateVolume("FishPush_A");
                current = CreateVolume("FishPush_B");
            }
            if (positionBuffer == null)
            {
                positionBuffer = new ComputeBuffer(MaxFish, 16);
                motionBuffer = new ComputeBuffer(MaxFish, 16);
                positionData = new NativeArray<float4>(MaxFish, Allocator.Persistent);
                motionData = new NativeArray<float4>(MaxFish, Allocator.Persistent);
            }
            return true;
        }

        private RenderTexture CreateVolume(string volumeName)
        {
            var texture = new RenderTexture(resolution.x, resolution.y, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
            {
                name = volumeName,
                dimension = TextureDimension.Tex3D,
                volumeDepth = resolution.z,
                enableRandomWrite = true,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave,
            };
            texture.Create();
            // 新建的貼圖內容未定義，先清成零。
            var active = RenderTexture.active;
            for (var z = 0; z < resolution.z; z++)
            {
                Graphics.SetRenderTarget(texture, 0, CubemapFace.Unknown, z);
                GL.Clear(false, true, Color.clear);
            }
            RenderTexture.active = active;
            return texture;
        }

        /// <summary>釋放 GPU 與原生緩衝，可重複呼叫；編輯模式驗證需在 finally 明確釋放（AQ-152）。</summary>
        internal void ReleaseResources()
        {
            if (previous != null) { previous.Release(); DestroyImmediate(previous); }
            if (current != null) { current.Release(); DestroyImmediate(current); }
            previous = current = null;
            positionBuffer?.Release();
            motionBuffer?.Release();
            positionBuffer = motionBuffer = null;
            if (positionData.IsCreated) positionData.Dispose();
            if (motionData.IsCreated) motionData.Dispose();
        }
    }
}
