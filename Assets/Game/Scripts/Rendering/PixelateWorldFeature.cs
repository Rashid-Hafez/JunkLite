using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace JunkLite.Rendering
{
    /// <summary>
    /// Retro world pixelation. The world, fog and VFX are pixelated, posterized and dithered in HDR before URP post.
    /// Characters stay full resolution. Bloom and grading run after this at full res, so light still reads smooth.
    ///
    /// Character mask: renderers on Character Layers are re-drawn into an R8 mask with this shader's
    /// CharacterMask pass as an override shader (alpha-clipped, occluded by _CameraDepthTexture).
    /// Works for opaque and transparent characters alike, whatever their own shader.
    /// Any other renderer (drone, interactables, fog cards, VFX) opts in through the PixelCrisp /
    /// PixelCrispAdditive / PixelCrispSolid rendering layers, usually set by a PixelateKeepCrisp component.
    ///
    /// Optional PixelVFX layer: remove it from the renderer's Transparent Layer Mask and put combat VFX on it.
    /// They are drawn low-res on top of everything (characters included), so hits stay pixelated over enemies.
    /// When the effect is off, that layer is drawn normally, so VFX never disappear.
    ///
    /// Optional PixelSmooth layer: remove it from the renderer's Transparent Layer Mask and put full-screen overlays on it
    /// (camera fog cards). They are drawn full res, depth-tested, after the pixelated composite, so they stay smooth over
    /// the pixel world. A per-pixel keep-crisp mask can't do that: a screen-wide card would un-pixelate everything behind it.
    /// When the effect is off, that layer is drawn normally at AfterRenderingTransparents.
    /// </summary>
    public sealed class PixelateWorldFeature : ScriptableRendererFeature
    {
        [SerializeField] Shader shader;
        [Tooltip("Layers kept full resolution (pixel-art characters). Default: Enemies + Player.")]
        [SerializeField] LayerMask characterLayers = (1 << 14) | (1 << 16);
        [Tooltip("Layers drawn low-res on top of characters (e.g. PixelVFX). Remove them from the renderer's Transparent Layer Mask.")]
        [SerializeField] LayerMask pixelVfxLayers = 0;
        [Tooltip("Layers drawn full res after pixelation (e.g. PixelSmooth for camera fog cards). Remove them from the renderer's Transparent Layer Mask.")]
        [SerializeField] LayerMask smoothOverlayLayers = 0;
        [Tooltip("On: the CQF volumetric fog (BeforeRenderingPostProcessing) is pixelated with the world, which hides raymarch noise. Off: fog stays smooth over the pixel world.")]
        [SerializeField] bool pixelateVolumetricFog = true;

        /// <summary>Rendering layer names (Tags &amp; Layers &gt; Rendering Layers) that keep a renderer full resolution.</summary>
        public const string CrispLayerName = "PixelCrisp";
        public const string CrispAdditiveLayerName = "PixelCrispAdditive";
        public const string CrispSolidLayerName = "PixelCrispSolid";

        /// <summary>Rendering layer bit for PixelCrisp / PixelCrispAdditive (0 when the layer isn't defined).</summary>
        public static uint CrispBit => LayerBit(CrispLayerName);
        public static uint CrispAdditiveBit => LayerBit(CrispAdditiveLayerName);
        public static uint CrispSolidBit => LayerBit(CrispSolidLayerName);

        static uint LayerBit(string name)
        {
            int index = RenderingLayerMask.NameToRenderingLayer(name);
            return index < 0 ? 0u : 1u << index;
        }

        Material m_Material;
        PixelatePass m_PixelatePass;
        LayerDrawPass m_FallbackPass;
        LayerDrawPass m_SmoothPass;

        public override void Create()
        {
            EnsureForwardTags();
#if UNITY_EDITOR
            if (shader == null) shader = Shader.Find("Hidden/JunkLite/PixelateWorld");
#endif
            CoreUtils.Destroy(m_Material);
            m_Material = shader != null ? CoreUtils.CreateEngineMaterial(shader) : null;

            // The CQF fog runs at BeforeRenderingPostProcessing; +/-1 puts us after or before it regardless of list order.
            m_PixelatePass = new PixelatePass
            {
                renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing + (pixelateVolumetricFog ? 1 : -1)
            };
            m_FallbackPass = new LayerDrawPass("Pixelate Layers (pixelation off)") { renderPassEvent = RenderPassEvent.AfterRenderingTransparents };
            // Same event as the pixelate pass, enqueued after it: URP keeps enqueue order within an event.
            m_SmoothPass = new LayerDrawPass("Pixelate Smooth Overlay") { renderPassEvent = m_PixelatePass.renderPassEvent };
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            ref CameraData cameraData = ref renderingData.cameraData;
            CameraType cameraType = cameraData.cameraType;
            if (cameraType != CameraType.Game && cameraType != CameraType.SceneView) return;

            // Pixelate base cameras with post only: skips UI/overlay/render-texture cameras that share the global volume.
            // Every other camera still gets the fallback, so layers removed from the Transparent Layer Mask never vanish.
            bool pixelCamera = cameraData.renderType != CameraRenderType.Overlay && cameraData.postProcessEnabled;
            PixelateWorldVolume volume = VolumeManager.instance.stack?.GetComponent<PixelateWorldVolume>();
            bool active = pixelCamera && m_Material != null && volume != null && volume.IsActive();

            if (active)
            {
                m_PixelatePass.Setup(m_Material, shader, volume, characterLayers, pixelVfxLayers, CrispBit, CrispAdditiveBit, CrispSolidBit);
                m_PixelatePass.ConfigureInput(ScriptableRenderPassInput.Depth);
                renderer.EnqueuePass(m_PixelatePass);
                if (smoothOverlayLayers.value != 0)
                {
                    m_SmoothPass.Setup(smoothOverlayLayers);
                    renderer.EnqueuePass(m_SmoothPass);
                }
            }
            else if ((pixelVfxLayers.value | smoothOverlayLayers.value) != 0)
            {
                m_FallbackPass.Setup(pixelVfxLayers | smoothOverlayLayers);
                renderer.EnqueuePass(m_FallbackPass);
            }
        }

        protected override void Dispose(bool disposing)
        {
            CoreUtils.Destroy(m_Material);
            m_Material = null;
        }

        // ---------------------------------------------------------------------------------------------

        // Filled in Create(): ShaderTagId can't be built in a ScriptableObject constructor or static initializer.
        static readonly List<ShaderTagId> s_ForwardTags = new List<ShaderTagId>(3);

        static void EnsureForwardTags()
        {
            if (s_ForwardTags.Count > 0) return;
            s_ForwardTags.Add(new ShaderTagId("UniversalForward"));
            s_ForwardTags.Add(new ShaderTagId("UniversalForwardOnly"));
            s_ForwardTags.Add(new ShaderTagId("SRPDefaultUnlit"));
        }

        static RendererListHandle CreateTransparentList(RenderGraph renderGraph, ContextContainer frameData, LayerMask layers)
        {
            var renderingData = frameData.Get<UniversalRenderingData>();
            var cameraData = frameData.Get<UniversalCameraData>();
            var lightData = frameData.Get<UniversalLightData>();
            DrawingSettings drawing = RenderingUtils.CreateDrawingSettings(s_ForwardTags, renderingData, cameraData, lightData, SortingCriteria.CommonTransparent);
            var filtering = new FilteringSettings(RenderQueueRange.transparent, layers);
            var listParams = new RendererListParams(renderingData.cullResults, drawing, filtering);
            return renderGraph.CreateRendererList(listParams);
        }

        sealed class PixelatePass : ScriptableRenderPass
        {
            static readonly int s_BlitTexture = Shader.PropertyToID("_BlitTexture");
            static readonly int s_BlitScaleBias = Shader.PropertyToID("_BlitScaleBias");
            static readonly int s_MaskTex = Shader.PropertyToID("_CharacterMaskTex");
            static readonly int s_SceneDepthTex = Shader.PropertyToID("_SceneDepthTex");
            static readonly int s_LowResTex = Shader.PropertyToID("_LowResTex");
            static readonly int s_SrcSize = Shader.PropertyToID("_SrcSize");
            static readonly int s_LowSize = Shader.PropertyToID("_LowSize");
            static readonly int s_Params0 = Shader.PropertyToID("_Params0");
            static readonly int s_Params1 = Shader.PropertyToID("_Params1");

            const int k_PassDownsample = 0;
            const int k_PassComposite = 1;
            const int k_PassVfx = 2;

            static readonly MaterialPropertyBlock s_Props = new MaterialPropertyBlock();

            Material m_Material;
            Shader m_Shader;
            PixelateWorldVolume m_Volume;
            LayerMask m_CharacterLayers;
            uint m_CrispBit;
            uint m_CrispAdditiveBit;
            uint m_CrispSolidBit;
            LayerMask m_VfxLayers;

            public PixelatePass()
            {
                requiresIntermediateTexture = true;
            }

            public void Setup(Material material, Shader shader, PixelateWorldVolume volume, LayerMask characterLayers, LayerMask vfxLayers,
                uint crispBit, uint crispAdditiveBit, uint crispSolidBit)
            {
                m_Material = material;
                m_Shader = shader;
                m_Volume = volume;
                m_CharacterLayers = characterLayers;
                m_CrispBit = crispBit;
                m_CrispAdditiveBit = crispAdditiveBit;
                m_CrispSolidBit = crispSolidBit;
                m_VfxLayers = vfxLayers;
            }

            class FullscreenData
            {
                public Material material;
                public int pass;
                public TextureHandle source;
                public TextureHandle mask;
                public TextureHandle sceneDepth;
                public TextureHandle lowRes;
                public Vector4 srcSize;
                public Vector4 lowSize;
                public Vector4 params0;
                public Vector4 params1;
            }

            class MaskData
            {
                public RendererListHandle characters;
                public RendererListHandle crisp;
                public RendererListHandle crispAdditive;
                public RendererListHandle crispSolid;
            }

            class VfxDrawData
            {
                public RendererListHandle list;
            }

            public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
            {
                var resourceData = frameData.Get<UniversalResourceData>();
                if (resourceData.isActiveTargetBackBuffer) return;

                TextureHandle sceneDepth = resourceData.cameraDepthTexture;
                TextureHandle source = resourceData.activeColorTexture;
                if (!sceneDepth.IsValid() || !source.IsValid()) return;

                TextureDesc srcDesc = renderGraph.GetTextureDesc(source);
                RenderTargetInfo srcInfo = renderGraph.GetRenderTargetInfo(source); // real size even for scaled descs
                int srcW = Mathf.Max(1, srcInfo.width);
                int srcH = Mathf.Max(1, srcInfo.height);
                // Whole-pixel blocks so the grid never alternates 2/3 px wide (e.g. at 0.85 render scale).
                int block = Mathf.Max(1, Mathf.RoundToInt(srcH / (float)Mathf.Max(1, m_Volume.targetHeight.value)));
                int lowW = (srcW + block - 1) / block;
                int lowH = (srcH + block - 1) / block;

                TextureDesc lowDesc = srcDesc;
                lowDesc.name = "_PixelateLowRes";
                lowDesc.sizeMode = TextureSizeMode.Explicit;
                lowDesc.width = lowW;
                lowDesc.height = lowH;
                lowDesc.msaaSamples = MSAASamples.None;
                lowDesc.bindTextureMS = false;
                lowDesc.filterMode = FilterMode.Point;
                lowDesc.clearBuffer = false;
                TextureHandle lowRes = renderGraph.CreateTexture(lowDesc);

                TextureDesc outDesc = srcDesc;
                outDesc.name = "_PixelateComposite";
                outDesc.clearBuffer = false;
                TextureHandle composite = renderGraph.CreateTexture(outDesc);

                // Character mask: full res, no MSAA, cleared to 0. Depth test is done in the shader against
                // _CameraDepthTexture, so no depth attachment (and no MSAA sample-count matching) is needed.
                TextureDesc maskDesc = srcDesc;
                maskDesc.name = "_PixelateCharacterMask";
                maskDesc.format = GraphicsFormat.R8_UNorm;
                maskDesc.msaaSamples = MSAASamples.None;
                maskDesc.bindTextureMS = false;
                maskDesc.filterMode = FilterMode.Point;
                maskDesc.clearBuffer = true;
                maskDesc.clearColor = Color.clear;
                TextureHandle mask = renderGraph.CreateTexture(maskDesc);

                using (var builder = renderGraph.AddRasterRenderPass<MaskData>("Pixelate World Character Mask", out var data))
                {
                    data.characters = CreateMaskList(renderGraph, frameData, m_CharacterLayers, uint.MaxValue, m_Shader, 3);
                    data.crisp = CreateMaskList(renderGraph, frameData, ~0, m_CrispBit, m_Shader, 4);
                    data.crispAdditive = CreateMaskList(renderGraph, frameData, ~0, m_CrispAdditiveBit, m_Shader, 5);
                    data.crispSolid = CreateMaskList(renderGraph, frameData, ~0, m_CrispSolidBit, m_Shader, 6);
                    builder.UseRendererList(data.characters);
                    builder.UseRendererList(data.crisp);
                    builder.UseRendererList(data.crispAdditive);
                    builder.UseRendererList(data.crispSolid);
                    builder.UseTexture(sceneDepth); // read as the URP global _CameraDepthTexture
                    builder.SetRenderAttachment(mask, 0, AccessFlags.Write);
                    builder.SetRenderFunc(static (MaskData d, RasterGraphContext ctx) =>
                    {
                        ctx.cmd.DrawRendererList(d.characters);
                        ctx.cmd.DrawRendererList(d.crisp);
                        ctx.cmd.DrawRendererList(d.crispAdditive);
                        ctx.cmd.DrawRendererList(d.crispSolid);
                    });
                }

                var srcSize = new Vector4(srcW, srcH, 1f / srcW, 1f / srcH);
                var lowSize = new Vector4(lowW, lowH, 1f / lowW, 1f / lowH);
                var params0 = new Vector4(m_Volume.sharpness.value, m_Volume.colorSteps.value, m_Volume.ditherStrength.value, m_Volume.highlightThreshold.value);
                var params1 = new Vector4(m_Volume.outlineStrength.value, 0f, (float)m_Volume.debugView.value, block);

                AddFullscreen(renderGraph, "Pixelate World Downsample", k_PassDownsample, source, lowRes,
                    mask, sceneDepth, TextureHandle.nullHandle, srcSize, lowSize, params0, params1);
                AddFullscreen(renderGraph, "Pixelate World Composite", k_PassComposite, source, composite,
                    mask, sceneDepth, lowRes, srcSize, lowSize, params0, params1);
                resourceData.cameraColor = composite;

                if (m_VfxLayers.value == 0) return;

                TextureDesc vfxDesc = lowDesc;
                vfxDesc.name = "_PixelateVfx";
                vfxDesc.format = GraphicsFormat.R16G16B16A16_SFloat; // needs alpha for premultiplied compositing
                vfxDesc.clearBuffer = true;
                vfxDesc.clearColor = Color.clear;
                TextureHandle vfx = renderGraph.CreateTexture(vfxDesc);

                using (var builder = renderGraph.AddRasterRenderPass<VfxDrawData>("Pixelate World VFX Draw", out var data))
                {
                    data.list = CreateTransparentList(renderGraph, frameData, m_VfxLayers);
                    builder.UseRendererList(data.list);
                    builder.SetRenderAttachment(vfx, 0, AccessFlags.Write);
                    builder.SetRenderFunc(static (VfxDrawData d, RasterGraphContext ctx) => ctx.cmd.DrawRendererList(d.list));
                }

                AddFullscreen(renderGraph, "Pixelate World VFX Composite", k_PassVfx, vfx, composite,
                    TextureHandle.nullHandle, TextureHandle.nullHandle, TextureHandle.nullHandle, srcSize, lowSize, params0, params1,
                    blendOntoDestination: true);
            }

            void AddFullscreen(RenderGraph renderGraph, string name, int pass, TextureHandle source, TextureHandle destination,
                TextureHandle mask, TextureHandle sceneDepth, TextureHandle lowRes,
                Vector4 srcSize, Vector4 lowSize, Vector4 params0, Vector4 params1, bool blendOntoDestination = false)
            {
                using (var builder = renderGraph.AddRasterRenderPass<FullscreenData>(name, out var data))
                {
                    data.material = m_Material;
                    data.pass = pass;
                    data.source = source;
                    data.mask = mask;
                    data.sceneDepth = sceneDepth;
                    data.lowRes = lowRes;
                    data.srcSize = srcSize;
                    data.lowSize = lowSize;
                    data.params0 = params0;
                    data.params1 = params1;

                    builder.UseTexture(source);
                    if (mask.IsValid()) builder.UseTexture(mask);
                    if (sceneDepth.IsValid()) builder.UseTexture(sceneDepth);
                    if (lowRes.IsValid()) builder.UseTexture(lowRes);
                    builder.SetRenderAttachment(destination, 0, blendOntoDestination ? AccessFlags.ReadWrite : AccessFlags.WriteAll);
                    builder.SetRenderFunc(static (FullscreenData d, RasterGraphContext ctx) => ExecuteFullscreen(d, ctx));
                }
            }

            static void ExecuteFullscreen(FullscreenData d, RasterGraphContext ctx)
            {
                // Property block is copied when the draw is recorded, so each pass keeps its own bindings.
                s_Props.Clear();
                s_Props.SetTexture(s_BlitTexture, (RTHandle)d.source);
                s_Props.SetVector(s_BlitScaleBias, new Vector4(1f, 1f, 0f, 0f));
                if (d.mask.IsValid()) s_Props.SetTexture(s_MaskTex, (RTHandle)d.mask);
                if (d.sceneDepth.IsValid()) s_Props.SetTexture(s_SceneDepthTex, (RTHandle)d.sceneDepth);
                if (d.lowRes.IsValid()) s_Props.SetTexture(s_LowResTex, (RTHandle)d.lowRes);
                s_Props.SetVector(s_SrcSize, d.srcSize);
                s_Props.SetVector(s_LowSize, d.lowSize);
                s_Props.SetVector(s_Params0, d.params0);
                s_Props.SetVector(s_Params1, d.params1);
                ctx.cmd.DrawProcedural(Matrix4x4.identity, d.material, d.pass, MeshTopology.Triangles, 3, 1, s_Props);
            }
        }

        // pass 3 = CharacterMask (hard clip), 4 = CrispMaskAlpha, 5 = CrispMaskAdditive, 6 = CrispMaskSolid (PixelateWorld.shader).
        // renderingLayers == 0 (layer not defined) gives an empty list.
        static RendererListHandle CreateMaskList(RenderGraph renderGraph, ContextContainer frameData, LayerMask layers,
            uint renderingLayers, Shader maskShader, int pass)
        {
            var renderingData = frameData.Get<UniversalRenderingData>();
            var cameraData = frameData.Get<UniversalCameraData>();
            var lightData = frameData.Get<UniversalLightData>();
            DrawingSettings drawing = RenderingUtils.CreateDrawingSettings(s_ForwardTags, renderingData, cameraData, lightData, SortingCriteria.None);
            drawing.overrideShader = maskShader;            // keeps each renderer's own textures/property blocks
            drawing.overrideShaderPassIndex = pass;
            drawing.perObjectData = PerObjectData.None;
            var filtering = new FilteringSettings(RenderQueueRange.all, layers, renderingLayers);
            var listParams = new RendererListParams(renderingData.cullResults, drawing, filtering);
            return renderGraph.CreateRendererList(listParams);
        }

        /// <summary>
        /// Draws transparent renderers on the given layers into the active camera colour, depth-tested.
        /// Used for the PixelSmooth overlay after the composite, and for PixelVFX/PixelSmooth when pixelation is off,
        /// so layers removed from the renderer's Transparent Layer Mask never vanish.
        /// </summary>
        sealed class LayerDrawPass : ScriptableRenderPass
        {
            readonly string m_Name;
            LayerMask m_Layers;

            public LayerDrawPass(string name) => m_Name = name;

            public void Setup(LayerMask layers) => m_Layers = layers;

            class PassData
            {
                public RendererListHandle list;
            }

            public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
            {
                var resourceData = frameData.Get<UniversalResourceData>();
                if (!resourceData.activeColorTexture.IsValid() || !resourceData.activeDepthTexture.IsValid()) return;
                using (var builder = renderGraph.AddRasterRenderPass<PassData>(m_Name, out var data))
                {
                    data.list = CreateTransparentList(renderGraph, frameData, m_Layers);
                    builder.UseRendererList(data.list);
                    builder.SetRenderAttachment(resourceData.activeColorTexture, 0, AccessFlags.ReadWrite);
                    builder.SetRenderAttachmentDepth(resourceData.activeDepthTexture, AccessFlags.Read);
                    builder.SetRenderFunc(static (PassData d, RasterGraphContext ctx) => ctx.cmd.DrawRendererList(d.list));
                }
            }
        }
    }
}
