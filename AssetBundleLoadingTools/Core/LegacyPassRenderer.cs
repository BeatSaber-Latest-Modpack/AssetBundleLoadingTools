using System.Collections.Generic;
using System.Linq;
using AssetBundleLoadingTools.Core.Conversion;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace AssetBundleLoadingTools.Core
{
    /// <summary>
    /// Draws shaders from old bundles that URP can't draw itself, with two kinds of passes:
    /// <list type="bullet">
    /// <item>Those of shaders that couldn't be converted to single pass instanced (see <see cref="LegacyBundles"/>), which would only appear in
    /// the left eye. Their passes have a LightMode of their own, so URP leaves them out, and they're drawn here once per eye as if it was a
    /// regular camera</item>
    /// <item>The built-in pipeline's passes (LightMode ForwardBase or Vertex) of renderers flagged by <see cref="EnableFor"/>, for bundles that
    /// weren't loaded through <see cref="LegacyBundles"/></item>
    /// </list>
    /// It also gives shaders from old bundles the directional light of e.g. a platform, if there is one. The game itself doesn't have any.
    /// </summary>
    internal static class LegacyPassRenderer
    {
        /// <summary>
        /// The rendering layer bit marking the renderers to draw the built-in pipeline's passes of
        /// </summary>
        private const uint RenderingLayer = 1u << 30;

        private static readonly int WorldSpaceLightPos0Id = Shader.PropertyToID("_WorldSpaceLightPos0");
        private static readonly int LightColor0Id = Shader.PropertyToID("_LightColor0");
        private static readonly int WorldSpaceCameraPosId = Shader.PropertyToID("_WorldSpaceCameraPos");

        private static readonly LightPass lightPass = new();
        private static readonly LegacyDrawPass opaquePass = new("AssetBundleLoadingTools Legacy (opaque)", RenderQueueRange.opaque,
            SortingCriteria.CommonOpaque, RenderPassEvent.AfterRenderingOpaques);
        private static readonly LegacyDrawPass transparentPass = new("AssetBundleLoadingTools Legacy (transparent)", RenderQueueRange.transparent,
            SortingCriteria.CommonTransparent, RenderPassEvent.AfterRenderingTransparents);

        private static bool enabled;
        private static bool hasFlaggedRenderers;
        private static bool hasPerEyeShaders;

        /// <summary>
        /// Marks the object's renderers, and starts drawing the passes if this is the first object that needs them.
        /// </summary>
        public static void EnableFor(GameObject gameObject)
        {
            foreach (var renderer in gameObject.GetComponentsInChildren<Renderer>(true))
            {
                // Everything from converted bundles is drawn without this
                if (renderer.sharedMaterials.All(static m => m == null || m.shader == null || ShaderInspector.IsFromConvertedBundle(m.shader))) continue;

                renderer.renderingLayerMask |= RenderingLayer;
                hasFlaggedRenderers = true;
            }

            if (hasFlaggedRenderers) Enable();
        }

        /// <summary>
        /// Starts drawing shaders that have to be drawn once per eye.
        /// </summary>
        public static void EnablePerEyeShaders()
        {
            hasPerEyeShaders = true;
            Enable();
        }

        public static void Disable()
        {
            enabled = false;
            RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
        }

        /// <summary>
        /// Starts what all shaders from old bundles need.
        /// </summary>
        public static void Enable()
        {
            if (enabled) return;
            enabled = true;
            RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
        }

        private static void OnBeginCameraRendering(ScriptableRenderContext context, Camera camera)
        {
            if (camera.cameraType is CameraType.Preview or CameraType.Reflection) return;
            if (!camera.TryGetComponent<UniversalAdditionalCameraData>(out var cameraData)) return;
            var renderer = cameraData.scriptableRenderer;
            if (renderer == null) return;

            renderer.EnqueuePass(lightPass);

            if (!hasFlaggedRenderers && !hasPerEyeShaders) return;

            renderer.EnqueuePass(opaquePass);
            renderer.EnqueuePass(transparentPass);
        }

        /// <summary>
        /// Sets the light inputs of the built-in render pipeline, which URP doesn't. Draws nothing.
        /// </summary>
        private class LightPass : ScriptableRenderPass
        {
            private bool hasLight;

            public LightPass()
            {
                renderPassEvent = RenderPassEvent.BeforeRendering;
            }

            public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
            {
                Light? brightest = null;

                foreach (var visibleLight in frameData.Get<UniversalRenderingData>().cullResults.visibleLights)
                {
                    if (visibleLight.lightType != LightType.Directional || visibleLight.light == null) continue;
                    if (brightest == null || visibleLight.light.intensity > brightest.intensity) brightest = visibleLight.light;
                }

                if (brightest == null && !hasLight) return;
                hasLight = brightest != null;

                // Light intensity was in gamma space in the built-in render pipeline
                Shader.SetGlobalVector(WorldSpaceLightPos0Id, brightest != null ? -brightest.transform.forward : Vector4.zero);
                Shader.SetGlobalVector(LightColor0Id, brightest != null ? (brightest.color * brightest.intensity).linear : Vector4.zero);
            }
        }

        private class LegacyDrawPass : ScriptableRenderPass
        {
            // Vertex: the older vertex-lit passes, which some unlit legacy shaders use as their only pass
            private static readonly List<ShaderTagId> BuiltInTags = [new("ForwardBase"), new("Vertex")];

            private static readonly List<ShaderTagId> PerEyeTags = LegacyShaderConverter.PerEyeLightModes.Select(static name => new ShaderTagId(name)).ToList();

            private readonly string name;
            private readonly RenderQueueRange queueRange;
            private readonly SortingCriteria sorting;

            public LegacyDrawPass(string name, RenderQueueRange queueRange, SortingCriteria sorting, RenderPassEvent passEvent)
            {
                this.name = name;
                this.queueRange = queueRange;
                this.sorting = sorting;
                profilingSampler = new ProfilingSampler(name);
                renderPassEvent = passEvent;
            }

            private class PassData
            {
                public RendererListHandle RendererList;
            }

            private class PerEyePassData
            {
                public readonly RendererListHandle[] RendererLists = new RendererListHandle[2];
                public TextureHandle Color;
                public TextureHandle Depth;
                public UniversalCameraData CameraData = null!;
                public bool RenderIntoTexture;
            }

            public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
            {
                var cameraData = frameData.Get<UniversalCameraData>();

                if (hasFlaggedRenderers)
                {
                    AddPass(renderGraph, frameData, name, CreateRendererList(renderGraph, frameData, BuiltInTags, RenderingLayer));
                }

                if (!hasPerEyeShaders) return;

                if (cameraData.xr.enabled && cameraData.xr.singlePassEnabled)
                {
                    AddPerEyePass(renderGraph, frameData, cameraData);
                }
                else
                {
                    AddPass(renderGraph, frameData, $"{name} regular", CreateRendererList(renderGraph, frameData, PerEyeTags, uint.MaxValue));
                }
            }

            private void AddPass(RenderGraph renderGraph, ContextContainer frameData, string passName, RendererListHandle rendererList)
            {
                var resourceData = frameData.Get<UniversalResourceData>();

                using var builder = renderGraph.AddRasterRenderPass<PassData>(passName, out var passData, profilingSampler);
                passData.RendererList = rendererList;
                builder.UseRendererList(passData.RendererList);
                builder.SetRenderAttachment(resourceData.activeColorTexture, 0);
                builder.SetRenderAttachmentDepth(resourceData.activeDepthTexture, AccessFlags.Write);
                // Converted shaders get textures like the Opaque Texture from global properties
                builder.UseAllGlobalTextures(true);
                builder.SetRenderFunc(static (PassData data, RasterGraphContext context) => context.cmd.DrawRendererList(data.RendererList));
            }

            private void AddPerEyePass(RenderGraph renderGraph, ContextContainer frameData, UniversalCameraData cameraData)
            {
                var resourceData = frameData.Get<UniversalResourceData>();

                using var builder = renderGraph.AddUnsafePass<PerEyePassData>($"{name} per eye", out var passData, profilingSampler);

                // A list can only be drawn once
                for (var eye = 0; eye < passData.RendererLists.Length; eye++)
                {
                    passData.RendererLists[eye] = CreateRendererList(renderGraph, frameData, PerEyeTags, uint.MaxValue);
                    builder.UseRendererList(passData.RendererLists[eye]);
                }

                passData.Color = resourceData.activeColorTexture;
                passData.Depth = resourceData.activeDepthTexture;
                passData.CameraData = cameraData;
                passData.RenderIntoTexture = !resourceData.isActiveTargetBackBuffer;
                builder.UseTexture(passData.Color, AccessFlags.ReadWrite);
                builder.UseTexture(passData.Depth, AccessFlags.ReadWrite);
                builder.UseAllGlobalTextures(true);
                builder.AllowGlobalStateModification(true);
                builder.SetRenderFunc(static (PerEyePassData data, UnsafeGraphContext context) => DrawPerEye(data, CommandBufferHelpers.GetNativeCommandBuffer(context.cmd)));
            }

            private static void DrawPerEye(PerEyePassData data, CommandBuffer cmd)
            {
                var cameraData = data.CameraData;
                cameraData.xr.StopSinglePass(cmd);

                for (var eye = 0; eye < data.RendererLists.Length; eye++)
                {
                    cmd.SetRenderTarget(data.Color, data.Depth, 0, CubemapFace.Unknown, cameraData.xr.GetTextureArraySlice(eye));
                    SetCamera(cmd, cameraData, eye, data.RenderIntoTexture);
                    cmd.DrawRendererList(data.RendererLists[eye]);
                }

                // The single values are only read by shaders that aren't instanced, but leave them as URP does: the left eye's
                SetCamera(cmd, cameraData, 0, data.RenderIntoTexture);
                cmd.SetRenderTarget(data.Color, data.Depth, 0, CubemapFace.Unknown, RenderTargetIdentifier.AllDepthSlices);
                cameraData.xr.StartSinglePass(cmd);
            }

            private static void SetCamera(CommandBuffer cmd, UniversalCameraData cameraData, int eye, bool renderIntoTexture)
            {
                var view = cameraData.GetViewMatrix(eye);
                RenderingUtils.SetViewAndProjectionMatrices(cmd, view, cameraData.GetGPUProjectionMatrix(renderIntoTexture, eye), true);
                cmd.SetGlobalVector(WorldSpaceCameraPosId, view.inverse.GetColumn(3));
            }

            private RendererListHandle CreateRendererList(RenderGraph renderGraph, ContextContainer frameData, List<ShaderTagId> tags, uint layers)
            {
                var renderingData = frameData.Get<UniversalRenderingData>();
                var drawingSettings = RenderingUtils.CreateDrawingSettings(tags, renderingData, frameData.Get<UniversalCameraData>(), frameData.Get<UniversalLightData>(), sorting);

                return renderGraph.CreateRendererList(new RendererListParams(renderingData.cullResults, drawingSettings, new FilteringSettings(queueRange, ~0, layers)));
            }
        }
    }
}
