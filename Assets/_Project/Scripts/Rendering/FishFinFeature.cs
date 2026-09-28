using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace Aquarium.Rendering
{
    /// <summary>
    /// 半透明魚鰭（AQ-94）：魚身在不透明 pass 裁掉魚鰭，魚鰭改由這個 Feature 以透明排序繪製
    /// （Aquarium/Fish Swim 的 LightMode = AquaFishFin），看得到鰭後面的水草。
    ///
    /// 插入點 BeforeRenderingSkybox：在不透明物件之後、水中吸收與 CopyColor（AfterRenderingSkybox）之前，
    /// 魚鰭會和魚身一樣被水色吸收，水面與玻璃的折射也取得到魚鰭。
    ///
    /// 魚鰭寫入深度，並另外把魚鰭深度（LightMode = AquaFishFinDepth）補進 _CameraDepthTexture：
    /// 景深與水中吸收讀的是這張深度貼圖，少了魚鰭，對焦中的鰭會被當成背景而模糊（AQ-91 dither 的散景圓點）。
    /// URP 在這個 pass 之前或之後複製深度都不影響：之後複製時，複製來源本身已含魚鰭。
    ///
    /// 由選單「Aquarium/Setup/Configure URP」加到專案的每個 Renderer。
    /// </summary>
    public sealed class FishFinFeature : ScriptableRendererFeature
    {
        [Tooltip("必須在水中吸收與 CopyColor（AfterRenderingSkybox）之前")]
        [SerializeField] private RenderPassEvent injectionPoint = RenderPassEvent.BeforeRenderingSkybox;

        private FishFinPass pass;

        public override void Create()
        {
            pass = new FishFinPass { renderPassEvent = injectionPoint };
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            renderer.EnqueuePass(pass);
        }
    }

    internal sealed class FishFinPass : ScriptableRenderPass
    {
        private static readonly ShaderTagId FinTag = new ShaderTagId("AquaFishFin");
        private static readonly ShaderTagId FinDepthTag = new ShaderTagId("AquaFishFinDepth");

        private sealed class PassData
        {
            public RendererListHandle Renderers;
        }

        public FishFinPass()
        {
            profilingSampler = new ProfilingSampler("Aquarium Fish Fins");
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            var cameraData = frameData.Get<UniversalCameraData>();
            if (cameraData.cameraType == CameraType.Preview || cameraData.cameraType == CameraType.Reflection) return;
            var resourceData = frameData.Get<UniversalResourceData>();
            if (resourceData.isActiveTargetBackBuffer) return;

            var renderingData = frameData.Get<UniversalRenderingData>();
            var lightData = frameData.Get<UniversalLightData>();
            // 魚的材質在 Geometry 佇列，所以不能只篩透明佇列；只有 Fish Swim 有這個 LightMode。
            var filterSettings = new FilteringSettings(RenderQueueRange.all);

            var finDraw = RenderingUtils.CreateDrawingSettings(FinTag, renderingData, cameraData, lightData, SortingCriteria.CommonTransparent);
            var finList = renderGraph.CreateRendererList(new RendererListParams(renderingData.cullResults, finDraw, filterSettings));
            using (var builder = renderGraph.AddRasterRenderPass<PassData>("Aquarium Fish Fins", out var data, profilingSampler))
            {
                data.Renderers = finList;
                builder.UseRendererList(finList);
                if (resourceData.mainShadowsTexture.IsValid()) builder.UseTexture(resourceData.mainShadowsTexture);
                if (resourceData.additionalShadowsTexture.IsValid()) builder.UseTexture(resourceData.additionalShadowsTexture);
                builder.SetRenderAttachment(resourceData.activeColorTexture, 0);
                builder.SetRenderAttachmentDepth(resourceData.activeDepthTexture, AccessFlags.ReadWrite);
                builder.SetRenderFunc(static (PassData d, RasterGraphContext context) => context.cmd.DrawRendererList(d.Renderers));
            }

            // 補進 _CameraDepthTexture。只在它是深度格式時處理（部分平台會複製成 R32 色彩貼圖，不能當深度附件）。
            var depthTexture = resourceData.cameraDepthTexture;
            if (!depthTexture.IsValid()) return;
            if (!GraphicsFormatUtility.IsDepthFormat(renderGraph.GetTextureDesc(depthTexture).format)) return;
            var depthDraw = RenderingUtils.CreateDrawingSettings(FinDepthTag, renderingData, cameraData, lightData, SortingCriteria.CommonOpaque);
            var depthList = renderGraph.CreateRendererList(new RendererListParams(renderingData.cullResults, depthDraw, filterSettings));
            using (var builder = renderGraph.AddRasterRenderPass<PassData>("Aquarium Fish Fin Depth", out var data, profilingSampler))
            {
                data.Renderers = depthList;
                builder.UseRendererList(depthList);
                builder.SetRenderAttachmentDepth(depthTexture, AccessFlags.ReadWrite);
                builder.SetRenderFunc(static (PassData d, RasterGraphContext context) => context.cmd.DrawRendererList(d.Renderers));
            }
        }
    }
}
