using Aquarium.Water;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace Aquarium.Rendering
{
    /// <summary>
    /// 水中透明物件（微粒、氣泡、AQ-39 光柱）先合成到缸內背景，水面／玻璃的折射才取得到；
    /// 專用 LightMode 避免被 URP 一般透明佇列重複畫。每種 LightMode 一個實例，GPU 耗時可分開量測。
    /// </summary>
    internal sealed class WaterParticlesPass : ScriptableRenderPass
    {
        private readonly ShaderTagId tag;
        private readonly string graphPassName;
        private sealed class PassData { public RendererListHandle Renderers; }

        public WaterParticlesPass(string lightMode, string name)
        {
            tag = new ShaderTagId(lightMode);
            graphPassName = name;
            profilingSampler = new ProfilingSampler(name);
            ConfigureInput(ScriptableRenderPassInput.Depth);
            requiresIntermediateTexture = true;
        }

        public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
        {
            var camera = frameData.Get<UniversalCameraData>();
            if (camera.cameraType == CameraType.Preview || camera.cameraType == CameraType.Reflection ||
                !WaterBody.TryGetActive(out _)) return;
            var resources = frameData.Get<UniversalResourceData>();
            if (resources.isActiveTargetBackBuffer) return;
            var rendering = frameData.Get<UniversalRenderingData>();
            var lights = frameData.Get<UniversalLightData>();
            var drawing = RenderingUtils.CreateDrawingSettings(tag, rendering, camera, lights, SortingCriteria.CommonTransparent);
            var filtering = new FilteringSettings(RenderQueueRange.transparent);
            var list = graph.CreateRendererList(new RendererListParams(rendering.cullResults, drawing, filtering));
            using (var builder = graph.AddRasterRenderPass<PassData>(graphPassName, out var data, profilingSampler))
            {
                data.Renderers = list;
                builder.UseRendererList(list);
                builder.UseTexture(resources.cameraDepthTexture);
                if (resources.mainShadowsTexture.IsValid()) builder.UseTexture(resources.mainShadowsTexture);
                if (resources.additionalShadowsTexture.IsValid()) builder.UseTexture(resources.additionalShadowsTexture);
                builder.SetRenderAttachment(resources.activeColorTexture, 0);
                builder.SetRenderAttachmentDepth(resources.activeDepthTexture, AccessFlags.Read);
                builder.SetRenderFunc(static (PassData d, RasterGraphContext context) => context.cmd.DrawRendererList(d.Renderers));
            }
        }
    }
}
