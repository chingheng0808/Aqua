using Aquarium.Water;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace Aquarium.Rendering
{
    /// <summary>
    /// 水中光學的 Renderer Feature，排入全域參數、水色吸收與體積光 pass：
    /// <list type="number">
    /// <item><see cref="WaterGlobalsPass"/>（BeforeRenderingOpaques）：把水體範圍、吸收與焦散參數設成全域變數，
    /// 不透明的水下 shader（焦散，AQ-28）與之後的水面、玻璃都讀這一組</item>
    /// <item><see cref="UnderwaterAbsorptionPass"/>（AQ-27）：全螢幕 pass，依攝影機射線在 <see cref="WaterBody"/> 內的路徑長度，
    /// 對 RGB 分別做 Beer-Lambert 衰減並混入散射色</item>
    /// <item><see cref="UnderwaterVolumetricPass"/>（AQ-34）：四分之一寬高取樣聚光燈陰影與焦散，
    /// 以深度雙邊上採樣合成可見光束</item>
    /// <item><see cref="WaterSurfacePass"/>（AQ-30/31）：先複製一份場景色，再繪製 LightMode = AquaWaterSurface 的水面</item>
    /// </list>
    ///
    /// 水面刻意畫在 CopyColor 之前：玻璃也是從 _CameraOpaqueTexture 取背景做折射，
    /// 若水面當一般透明物件畫在玻璃之後，會把前玻璃整片蓋掉；畫在這裡則玻璃取到的背景已含水面。
    /// 參數來自 Volume 的 <see cref="UnderwaterVolume"/>。類別名稱沿用 AQ-27，改名會讓 Renderer 上已序列化的 Feature 失去腳本。
    ///
    /// 插入點預設 AfterRenderingSkybox：在不透明物件之後、CopyColor 之前。
    /// 玻璃與水面等透明物件疊在上面，而 _CameraOpaqueTexture 已含水色，之後水面折射取樣時不必重算。
    ///
    /// 由選單「Aquarium/Setup/Configure URP」加到專案的每個 Renderer。
    /// </summary>
    public sealed class UnderwaterAbsorptionFeature : ScriptableRendererFeature
    {
        [SerializeField] private Shader shader;
        [SerializeField] private Shader volumetricShader;
        [Tooltip("焦散貼圖烘焙（AQ-73）；留空時以 Shader.Find 尋找")]
        [SerializeField] private Shader causticsBakeShader;

        [Tooltip("必須在 CopyColor（AfterRenderingSkybox 之後）之前，水面折射取到的 opaque texture 才含有水色")]
        [SerializeField] private RenderPassEvent injectionPoint = RenderPassEvent.AfterRenderingSkybox;

        private Material material;
        private Material volumetricMaterial;
        private Material causticsBakeMaterial;
        private UnderwaterAbsorptionPass pass;
        private UnderwaterVolumetricPass volumetricPass;
        private WaterGlobalsPass globalsPass;
        private WaterSurfacePass surfacePass;
        private WaterParticlesPass particlesPass;
        private WaterParticlesPass shaftsPass;
        private WaterParticlesPass foodPass;

        internal Shader Shader
        {
            get => shader;
            set => shader = value;
        }

        internal Shader VolumetricShader
        {
            get => volumetricShader;
            set => volumetricShader = value;
        }

        internal Shader CausticsBakeShader
        {
            get => causticsBakeShader;
            set => causticsBakeShader = value;
        }

        public override void Create()
        {
            if (shader == null) shader = Shader.Find(UnderwaterAbsorptionPass.ShaderName);
            // 執行時後備搜尋不能寫回序列化欄位；否則 Configure URP 會誤以為
            // Renderer Data 已保存 shader 參照，實際 build 卻可能剔除 Hidden shader。
            var runtimeVolumetricShader = volumetricShader != null
                ? volumetricShader : Shader.Find(UnderwaterVolumetricPass.ShaderName);
            CoreUtils.Destroy(material);
            CoreUtils.Destroy(volumetricMaterial);
            material = shader != null ? CoreUtils.CreateEngineMaterial(shader) : null;
            volumetricMaterial = runtimeVolumetricShader != null ? CoreUtils.CreateEngineMaterial(runtimeVolumetricShader) : null;
            var runtimeBakeShader = causticsBakeShader != null ? causticsBakeShader : Shader.Find(WaterGlobalsPass.BakeShaderName);
            CoreUtils.Destroy(causticsBakeMaterial);
            causticsBakeMaterial = runtimeBakeShader != null ? CoreUtils.CreateEngineMaterial(runtimeBakeShader) : null;
            pass = new UnderwaterAbsorptionPass(material) { renderPassEvent = injectionPoint };
            volumetricPass = new UnderwaterVolumetricPass(volumetricMaterial) { renderPassEvent = injectionPoint };
            globalsPass = new WaterGlobalsPass(causticsBakeMaterial) { renderPassEvent = RenderPassEvent.BeforeRenderingOpaques };
            surfacePass = new WaterSurfacePass { renderPassEvent = injectionPoint };
            particlesPass = new WaterParticlesPass("AquaWaterParticles", "Aquarium Water Particles") { renderPassEvent = injectionPoint };
            shaftsPass = new WaterParticlesPass("AquaLightShafts", "Aquarium Light Shafts") { renderPassEvent = injectionPoint };
            foodPass = new WaterParticlesPass("AquaFoodFlakes", "Aquarium Food Flakes") { renderPassEvent = injectionPoint };
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            renderer.EnqueuePass(globalsPass);
            if (material != null) renderer.EnqueuePass(pass);
            if (volumetricMaterial != null) renderer.EnqueuePass(volumetricPass);
            // 光柱（AQ-39）與微粒自行計算到攝影機的吸收，再加入水面／玻璃將取樣的場景色。
            // 光柱是疊加式，先畫；半透明微粒在其上。
            renderer.EnqueuePass(shaftsPass);
            renderer.EnqueuePass(particlesPass);
            // 同一個插入點依加入順序執行：水面在微粒之後畫，取到的場景色已含水色與光束。
            renderer.EnqueuePass(surfacePass);
            // 飼料漂在水面下 2 mm：水面以 Blend One Zero 覆寫顏色，必須在水面之後畫才看得到。
            renderer.EnqueuePass(foodPass);
        }

        protected override void Dispose(bool disposing)
        {
            CoreUtils.Destroy(material);
            CoreUtils.Destroy(volumetricMaterial);
            CoreUtils.Destroy(causticsBakeMaterial);
            material = null;
            volumetricMaterial = null;
            causticsBakeMaterial = null;
            WaterGlobalsPass.ReleaseCausticsTexture();
        }
    }

    internal sealed class UnderwaterAbsorptionPass : ScriptableRenderPass
    {
        public const string ShaderName = "Hidden/Aquarium/UnderwaterAbsorption";

        private readonly Material material;

        private sealed class PassData
        {
            public TextureHandle Source;
            public Material Material;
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
            if (!WaterBody.TryGetActive(out _)) return;

            var resourceData = frameData.Get<UniversalResourceData>();
            if (resourceData.isActiveTargetBackBuffer) return;

            var source = resourceData.activeColorTexture;
            var descriptor = renderGraph.GetTextureDesc(source);
            descriptor.name = "_AquaUnderwaterColor";
            descriptor.clearBuffer = false;
            var destination = renderGraph.CreateTexture(descriptor);

            using (var builder = renderGraph.AddRasterRenderPass<PassData>("Aquarium Underwater Absorption", out var data, profilingSampler))
            {
                data.Source = source;
                data.Material = material;

                builder.UseTexture(source);
                builder.UseTexture(resourceData.cameraDepthTexture);
                builder.SetRenderAttachment(destination, 0);
                // 水體範圍與吸收係數是 WaterGlobalsPass 設好的全域變數。
                builder.SetRenderFunc(static (PassData d, RasterGraphContext context) =>
                {
                    Blitter.BlitTexture(context.cmd, d.Source, new Vector4(1f, 1f, 0f, 0f), d.Material, 0);
                });
            }

            // 之後的 pass（透明物件、後製）改畫在含水色的貼圖上。
            resourceData.cameraColor = destination;
        }
    }

    /// <summary>四分之一寬高 ray-march，再以場景深度作雙邊上採樣合成（AQ-34）。</summary>
    internal sealed class UnderwaterVolumetricPass : ScriptableRenderPass
    {
        public const string ShaderName = "Hidden/Aquarium/UnderwaterVolumetric";
        private static readonly int LowResId = Shader.PropertyToID("_AquaVolumeLowRes");
        private static readonly int LowResTexelSizeId = Shader.PropertyToID("_AquaVolumeLowResTexelSize");
        private readonly Material material;

        private sealed class PassData
        {
            public TextureHandle Source;
            public Material Material;
            public Vector4 TexelSize;
        }

        public UnderwaterVolumetricPass(Material material)
        {
            this.material = material;
            profilingSampler = new ProfilingSampler("Aquarium Underwater Volumetric");
            ConfigureInput(ScriptableRenderPassInput.Depth);
            requiresIntermediateTexture = true;
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            var cameraData = frameData.Get<UniversalCameraData>();
            if (cameraData.cameraType == CameraType.Preview || cameraData.cameraType == CameraType.Reflection) return;

            var settings = VolumeManager.instance.stack.GetComponent<UnderwaterVolume>();
            if (settings == null || !settings.IsActive() || settings.volumetricIntensity.value <= 0f) return;
            if (!WaterBody.TryGetActive(out _)) return;

            var resourceData = frameData.Get<UniversalResourceData>();
            if (resourceData.isActiveTargetBackBuffer) return;

            var source = resourceData.activeColorTexture;
            var lowDesc = renderGraph.GetTextureDesc(source);
            lowDesc.name = "_AquaVolumeQuarterRes";
            lowDesc.width = Mathf.Max(1, lowDesc.width / 4);
            lowDesc.height = Mathf.Max(1, lowDesc.height / 4);
            // alpha 存 eyeDepth 供雙邊上採樣。不能沿用 camera color 的格式：
            // HDR 32-bit 精度是 B10G11R11，沒有 alpha 通道，深度會整個遺失。
            lowDesc.format = GraphicsFormat.R16G16B16A16_SFloat;
            lowDesc.msaaSamples = MSAASamples.None;
            lowDesc.bindTextureMS = false;
            lowDesc.clearBuffer = false;
            var lowRes = renderGraph.CreateTexture(lowDesc);
            var texelSize = new Vector4(1f / lowDesc.width, 1f / lowDesc.height, lowDesc.width, lowDesc.height);

            using (var builder = renderGraph.AddRasterRenderPass<PassData>("Aquarium Volumetric Raymarch", out var data, profilingSampler))
            {
                data.Source = source;
                data.Material = material;
                data.TexelSize = texelSize;
                builder.UseTexture(source);
                builder.UseTexture(resourceData.cameraDepthTexture);
                builder.SetRenderAttachment(lowRes, 0);
                builder.SetGlobalTextureAfterPass(lowRes, LowResId);
                builder.AllowGlobalStateModification(true);
                builder.SetRenderFunc(static (PassData d, RasterGraphContext context) =>
                {
                    context.cmd.SetGlobalVector(LowResTexelSizeId, d.TexelSize);
                    Blitter.BlitTexture(context.cmd, d.Source, new Vector4(1f, 1f, 0f, 0f), d.Material, 0);
                });
            }

            var fullDesc = renderGraph.GetTextureDesc(source);
            fullDesc.name = "_AquaVolumeComposited";
            fullDesc.clearBuffer = false;
            var destination = renderGraph.CreateTexture(fullDesc);

            using (var builder = renderGraph.AddRasterRenderPass<PassData>("Aquarium Volumetric Upsample", out var data, profilingSampler))
            {
                data.Source = source;
                data.Material = material;
                builder.UseTexture(source);
                builder.UseTexture(lowRes);
                builder.UseTexture(resourceData.cameraDepthTexture);
                builder.SetRenderAttachment(destination, 0);
                builder.SetRenderFunc(static (PassData d, RasterGraphContext context) =>
                {
                    Blitter.BlitTexture(context.cmd, d.Source, new Vector4(1f, 1f, 0f, 0f), d.Material, 1);
                });
            }

            resourceData.cameraColor = destination;
        }
    }

    /// <summary>
    /// 水面（AQ-30/31）：複製目前的場景色到 _AquaSceneColor，再以 LightMode = AquaWaterSurface
    /// 繪製水面，折射與水下反射從這份複本取樣（此時 _CameraOpaqueTexture 還沒產生）。
    ///
    /// 水面寫入深度：之後的透明物件（後玻璃）位於水面後方時會被擋住，不會疊到水面上。
    /// URP 的前向透明 pass 不畫這個 LightMode，所以水面只會在這裡畫一次。
    /// </summary>
    internal sealed class WaterSurfacePass : ScriptableRenderPass
    {
        public static readonly ShaderTagId ShaderTag = new ShaderTagId("AquaWaterSurface");
        private static readonly int SceneColorId = Shader.PropertyToID("_AquaSceneColor");

        private sealed class CopyPassData
        {
            public TextureHandle Source;
        }

        private sealed class DrawPassData
        {
            public RendererListHandle Renderers;
        }

        public WaterSurfacePass()
        {
            profilingSampler = new ProfilingSampler("Aquarium Water Surface");
            ConfigureInput(ScriptableRenderPassInput.Depth);
            requiresIntermediateTexture = true;
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            var cameraData = frameData.Get<UniversalCameraData>();
            if (cameraData.cameraType == CameraType.Preview || cameraData.cameraType == CameraType.Reflection) return;
            if (!WaterBody.TryGetActive(out _)) return;

            var resourceData = frameData.Get<UniversalResourceData>();
            if (resourceData.isActiveTargetBackBuffer) return;

            var renderingData = frameData.Get<UniversalRenderingData>();
            var lightData = frameData.Get<UniversalLightData>();
            var drawSettings = RenderingUtils.CreateDrawingSettings(ShaderTag, renderingData, cameraData, lightData,
                SortingCriteria.CommonTransparent);
            var filterSettings = new FilteringSettings(RenderQueueRange.all);
            var rendererList = renderGraph.CreateRendererList(
                new RendererListParams(renderingData.cullResults, drawSettings, filterSettings));

            var source = resourceData.activeColorTexture;
            var copyDesc = renderGraph.GetTextureDesc(source);
            copyDesc.name = "_AquaSceneColor";
            copyDesc.msaaSamples = MSAASamples.None;
            copyDesc.bindTextureMS = false;
            copyDesc.clearBuffer = false;
            var sceneCopy = renderGraph.CreateTexture(copyDesc);

            using (var builder = renderGraph.AddRasterRenderPass<CopyPassData>("Aquarium Water Surface Copy", out var data, profilingSampler))
            {
                data.Source = source;
                builder.UseTexture(source);
                builder.SetRenderAttachment(sceneCopy, 0);
                builder.SetGlobalTextureAfterPass(sceneCopy, SceneColorId);
                builder.SetRenderFunc(static (CopyPassData d, RasterGraphContext context) =>
                {
                    Blitter.BlitTexture(context.cmd, d.Source, new Vector4(1f, 1f, 0f, 0f), 0f, false);
                });
            }

            using (var builder = renderGraph.AddRasterRenderPass<DrawPassData>("Aquarium Water Surface Draw", out var data, profilingSampler))
            {
                data.Renderers = rendererList;
                builder.UseRendererList(rendererList);
                builder.UseTexture(sceneCopy);
                builder.UseTexture(resourceData.cameraDepthTexture);
                builder.SetRenderAttachment(resourceData.activeColorTexture, 0);
                builder.SetRenderAttachmentDepth(resourceData.activeDepthTexture, AccessFlags.ReadWrite);
                builder.SetRenderFunc(static (DrawPassData d, RasterGraphContext context) =>
                {
                    context.cmd.DrawRendererList(d.Renderers);
                });
            }
        }
    }
}

namespace Aquarium.Rendering
{
    /// <summary>
    /// 在不透明物件之前，把水中光學參數設成全域 shader 變數（AQ-28）。
    /// Volume 關閉或場景沒有水體時也照樣設定（強度 0），避免殘留上一台攝影機或上一幀的值。
    /// </summary>
    internal sealed class WaterGlobalsPass : ScriptableRenderPass
    {
        internal static void ReleaseCausticsTexture()
        {
            causticsTexture?.Release();
            causticsTexture = null;
            volumeCausticsTexture?.Release(); volumeCausticsTexture = null;
            bakedFrame = -1;
        }

        private static readonly int BoundsMinId = Shader.PropertyToID("_AquaWaterBoundsMin");
        private static readonly int BoundsMaxId = Shader.PropertyToID("_AquaWaterBoundsMax");
        private static readonly int AbsorptionId = Shader.PropertyToID("_AquaWaterAbsorption");
        private static readonly int ScatterColorId = Shader.PropertyToID("_AquaWaterScatterColor");
        private static readonly int CausticsParams0Id = Shader.PropertyToID("_AquaCausticsParams0");
        private static readonly int CausticsParams1Id = Shader.PropertyToID("_AquaCausticsParams1");
        private static readonly int VolumetricParamsId = Shader.PropertyToID("_AquaVolumetricParams");
        private static readonly int VolumetricParams1Id = Shader.PropertyToID("_AquaVolumetricParams1");
        private static readonly int CausticsTextureId = Shader.PropertyToID("_AquaCausticsTexture");
        private static readonly int VolumeCausticsTextureId = Shader.PropertyToID("_AquaVolumeCausticsTexture");
        private static readonly int BounceParamsId = Shader.PropertyToID("_AquaBounceParams");

        public const string BakeShaderName = "Hidden/Aquarium/CausticsBake";
        /// <summary>焦散貼圖邊長（像素）；一個週期 8 格（Caustics.hlsl 的 AQUA_CAUSTICS_TILE），每格 64 像素。</summary>
        private const int CausticsTextureSize = 512;

        // 所有攝影機共用一張焦散貼圖，每幀只烘焙一次（Scene 視窗等其他攝影機直接沿用）。
        private static RTHandle causticsTexture, volumeCausticsTexture;
        private static int bakedFrame = -1;
        private static Vector4 bakedParams0, bakedParams1, bakedVolume0, bakedVolume1;
        private readonly Material bakeMaterial;

        private sealed class PassData
        {
            public Material BakeMaterial;
            public TextureHandle CausticsTexture, VolumeTexture;
            public bool Bake;
            public Vector4 BoundsMin;
            public Vector4 BoundsMax;
            public Vector4 Absorption;
            public Vector4 ScatterColor;
            public Vector4 CausticsParams0;
            public Vector4 CausticsParams1;
            public Vector4 VolumetricParams;
            public Vector4 VolumetricParams1;
            public Vector4 BounceParams;
        }

        public WaterGlobalsPass(Material causticsBakeMaterial)
        {
            bakeMaterial = causticsBakeMaterial;
            profilingSampler = new ProfilingSampler("Aquarium Water Globals");
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            var settings = VolumeManager.instance.stack.GetComponent<UnderwaterVolume>();
            var hasWater = WaterBody.TryGetActive(out var bounds);
            var absorptionActive = hasWater && settings != null && settings.IsActive();
            var causticsActive = hasWater && settings != null && settings.enable.value;

            using (var builder = renderGraph.AddUnsafePass<PassData>("Aquarium Water Globals", out var data, profilingSampler))
            {
                data.BoundsMin = hasWater ? bounds.min : Vector3.zero;
                data.BoundsMax = hasWater ? bounds.max : Vector3.zero;
                data.Absorption = absorptionActive ? settings.EffectiveAbsorption : Vector3.zero;
                var scatter = settings != null ? settings.scatterColor.value : Color.black;
                data.ScatterColor = new Vector4(scatter.r, scatter.g, scatter.b, 0f);
                data.CausticsParams0 = causticsActive ? settings.CausticsParams0 : Vector4.zero;
                data.CausticsParams1 = settings != null ? settings.CausticsParams1 : Vector4.zero;
                data.VolumetricParams = settings != null ? settings.VolumetricParams : Vector4.zero;
                data.VolumetricParams1 = settings != null ? settings.VolumetricParams1 : Vector4.zero;
                data.BounceParams = hasWater && settings != null ? settings.BounceParams : Vector4.zero;

                // 焦散貼圖（AQ-73）：有焦散時每幀烘焙一次，之後的不透明與水下 shader 只取樣貼圖。
                data.Bake = causticsActive && bakeMaterial != null && (bakedFrame != Time.frameCount ||
                    bakedParams0 != data.CausticsParams0 || bakedParams1 != data.CausticsParams1 ||
                    bakedVolume0 != data.VolumetricParams || bakedVolume1 != data.VolumetricParams1);
                data.BakeMaterial = bakeMaterial;
                if (causticsActive && bakeMaterial != null)
                {
                    if (causticsTexture == null)
                        causticsTexture = RTHandles.Alloc(CausticsTextureSize, CausticsTextureSize, colorFormat: GraphicsFormat.R16G16_SFloat,
                            filterMode: FilterMode.Bilinear, wrapMode: TextureWrapMode.Repeat, name: "_AquaCausticsTexture");
                    data.CausticsTexture = renderGraph.ImportTexture(causticsTexture);
                    builder.UseTexture(data.CausticsTexture, AccessFlags.ReadWrite);
                    if (data.VolumetricParams.x > 0 && data.VolumetricParams1.x > 0 && data.VolumetricParams1.z > .5f)
                    {
                        if (volumeCausticsTexture == null) volumeCausticsTexture = RTHandles.Alloc(256,256,colorFormat:GraphicsFormat.R16G16_SFloat,
                            filterMode:FilterMode.Bilinear,wrapMode:TextureWrapMode.Repeat,name:"_AquaVolumeCausticsTexture");
                        data.VolumeTexture = renderGraph.ImportTexture(volumeCausticsTexture);
                        builder.UseTexture(data.VolumeTexture, AccessFlags.ReadWrite);
                    }
                    if (data.Bake)
                    {
                        bakedFrame = Time.frameCount; bakedParams0 = data.CausticsParams0; bakedParams1 = data.CausticsParams1;
                        bakedVolume0 = data.VolumetricParams; bakedVolume1 = data.VolumetricParams1;
                    }
                }

                // 沒有任何輸出附件，必須明確禁止剔除，否則 Render Graph 會把這個 pass 丟掉。
                builder.AllowPassCulling(false);
                builder.AllowGlobalStateModification(true);
                builder.SetRenderFunc(static (PassData d, UnsafeGraphContext context) =>
                {
                    var cmd = context.cmd;
                    cmd.SetGlobalVector(BoundsMinId, d.BoundsMin);
                    cmd.SetGlobalVector(BoundsMaxId, d.BoundsMax);
                    cmd.SetGlobalVector(AbsorptionId, d.Absorption);
                    cmd.SetGlobalVector(ScatterColorId, d.ScatterColor);
                    cmd.SetGlobalVector(CausticsParams0Id, d.CausticsParams0);
                    cmd.SetGlobalVector(CausticsParams1Id, d.CausticsParams1);
                    cmd.SetGlobalVector(VolumetricParamsId, d.VolumetricParams);
                    cmd.SetGlobalVector(VolumetricParams1Id, d.VolumetricParams1);
                    cmd.SetGlobalVector(BounceParamsId, d.BounceParams);
                    if (!d.CausticsTexture.IsValid()) return;
                    if (d.Bake)
                    {
                        cmd.SetRenderTarget(d.CausticsTexture);
                        cmd.DrawProcedural(Matrix4x4.identity, d.BakeMaterial, 0, MeshTopology.Triangles, 3);
                    }
                    cmd.SetGlobalTexture(CausticsTextureId, d.CausticsTexture);
                    if (d.VolumeTexture.IsValid())
                    {
                        if (d.Bake)
                        {
                            cmd.SetRenderTarget(d.VolumeTexture);
                            cmd.DrawProcedural(Matrix4x4.identity,d.BakeMaterial,1,MeshTopology.Triangles,3);
                        }
                        cmd.SetGlobalTexture(VolumeCausticsTextureId,d.VolumeTexture);
                    }
                });
            }
        }
    }
}
