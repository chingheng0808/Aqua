using Aquarium.Water;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace Aquarium.Rendering
{
    /// <summary>
    /// 水中吸收與散射（AQ-27）。全螢幕 pass：依攝影機射線在 <see cref="WaterBody"/> 內的路徑長度，
    /// 對 RGB 分別做 Beer-Lambert 衰減並混入散射色。參數來自 Volume 的 <see cref="UnderwaterVolume"/>。
    ///
    /// 插入點預設 AfterRenderingSkybox：在不透明物件之後、CopyColor 之前。
    /// 玻璃與水面等透明物件疊在上面，而 _CameraOpaqueTexture 已含水色，之後水面折射取樣時不必重算。
    ///
    /// 由選單「Aquarium/Setup/Configure URP」加到專案的每個 Renderer。
    /// </summary>
    public sealed class UnderwaterAbsorptionFeature : ScriptableRendererFeature
    {
        [SerializeField] private Shader shader;

        [Tooltip("必須在 CopyColor（AfterRenderingSkybox 之後）之前，水面折射取到的 opaque texture 才含有水色")]
        [SerializeField] private RenderPassEvent injectionPoint = RenderPassEvent.AfterRenderingSkybox;

        private Material material;
        private UnderwaterAbsorptionPass pass;

        internal Shader Shader
        {
            get => shader;
            set => shader = value;
        }

        public override void Create()
        {
            if (shader == null) shader = Shader.Find(UnderwaterAbsorptionPass.ShaderName);
            CoreUtils.Destroy(material);
            material = shader != null ? CoreUtils.CreateEngineMaterial(shader) : null;
            pass = new UnderwaterAbsorptionPass(material) { renderPassEvent = injectionPoint };
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            if (material == null) return;
            renderer.EnqueuePass(pass);
        }

        protected override void Dispose(bool disposing)
        {
            CoreUtils.Destroy(material);
            material = null;
        }
    }

    internal sealed class UnderwaterAbsorptionPass : ScriptableRenderPass
    {
        public const string ShaderName = "Hidden/Aquarium/UnderwaterAbsorption";

        private static readonly int BoundsMinId = Shader.PropertyToID("_AquaWaterBoundsMin");
        private static readonly int BoundsMaxId = Shader.PropertyToID("_AquaWaterBoundsMax");
        private static readonly int AbsorptionId = Shader.PropertyToID("_AquaWaterAbsorption");
        private static readonly int ScatterColorId = Shader.PropertyToID("_AquaWaterScatterColor");

        private readonly Material material;

        private sealed class PassData
        {
            public TextureHandle Source;
            public Material Material;
            public Vector4 BoundsMin;
            public Vector4 BoundsMax;
            public Vector4 Absorption;
            public Vector4 ScatterColor;
        }

        public UnderwaterAbsorptionPass(Material material)
        {
            this.material = material;
            profilingSampler = new ProfilingSampler("Aquarium Underwater Absorption");
            // 需要深度重建世界座標；讀寫同一張 color 不可行，所以要求中介貼圖再交換。
            ConfigureInput(ScriptableRenderPassInput.Depth);
            requiresIntermediateTexture = true;
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            var cameraData = frameData.Get<UniversalCameraData>();
            if (cameraData.cameraType == CameraType.Preview || cameraData.cameraType == CameraType.Reflection) return;

            var settings = VolumeManager.instance.stack.GetComponent<UnderwaterVolume>();
            if (settings == null || !settings.IsActive()) return;
            if (!WaterBody.TryGetActive(out var bounds)) return;

            var resourceData = frameData.Get<UniversalResourceData>();
            if (resourceData.isActiveTargetBackBuffer) return;

            var source = resourceData.activeColorTexture;
            var descriptor = renderGraph.GetTextureDesc(source);
            descriptor.name = "_AquaUnderwaterColor";
            descriptor.clearBuffer = false;
            var destination = renderGraph.CreateTexture(descriptor);

            var scatter = settings.scatterColor.value;
            using (var builder = renderGraph.AddRasterRenderPass<PassData>("Aquarium Underwater Absorption", out var data, profilingSampler))
            {
                data.Source = source;
                data.Material = material;
                data.BoundsMin = bounds.min;
                data.BoundsMax = bounds.max;
                data.Absorption = settings.EffectiveAbsorption;
                data.ScatterColor = new Vector4(scatter.r, scatter.g, scatter.b, 0f);

                builder.UseTexture(source);
                builder.UseTexture(resourceData.cameraDepthTexture);
                builder.SetRenderAttachment(destination, 0);
                // 參數設成全域，之後的水面、玻璃 shader 可以直接讀同一組值。
                builder.AllowGlobalStateModification(true);
                builder.SetRenderFunc(static (PassData d, RasterGraphContext context) =>
                {
                    var cmd = context.cmd;
                    cmd.SetGlobalVector(BoundsMinId, d.BoundsMin);
                    cmd.SetGlobalVector(BoundsMaxId, d.BoundsMax);
                    cmd.SetGlobalVector(AbsorptionId, d.Absorption);
                    cmd.SetGlobalVector(ScatterColorId, d.ScatterColor);
                    Blitter.BlitTexture(cmd, d.Source, new Vector4(1f, 1f, 0f, 0f), d.Material, 0);
                });
            }

            // 之後的 pass（透明物件、後製）改畫在含水色的貼圖上。
            resourceData.cameraColor = destination;
        }
    }
}
