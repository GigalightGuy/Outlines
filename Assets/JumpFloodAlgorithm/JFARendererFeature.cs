using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RendererUtils;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

namespace Outlines {

    [Serializable]
    public struct JFASettings {
        public LayerMask layerMask;

        [Range(0, 100)]
        public float outlineWidth;
        public Color outlineColor;
    }

    public class JFARendererFeature : ScriptableRendererFeature {

        [SerializeField] Shader        seedShader;
        [SerializeField] ComputeShader fillShader;
        [SerializeField] ComputeShader composeShader;
        [SerializeField] JFASettings   settings;

        JFARenderPass renderPass;

        Material seedMaterial;

        public override void Create() {
            seedMaterial = new(seedShader);
            renderPass = new JFARenderPass(seedMaterial, fillShader, composeShader, settings);

            renderPass.renderPassEvent = RenderPassEvent.AfterRenderingTransparents;
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData) {
            if (renderingData.cameraData.cameraType == CameraType.Game) {
                renderer.EnqueuePass(renderPass);
            }
        }

        protected override void Dispose(bool disposing) {
            if (Application.isPlaying) {
                Destroy(seedMaterial);
            } else {
                DestroyImmediate(seedMaterial);
            }
        }
    }

    public class JFARenderPass : ScriptableRenderPass {

        public class SeedPassData {
            public Material material;

            public RendererListHandle rendererList;
        }

        public class FillPassData {
            public ComputeShader fillShader;
            public ComputeShader composeShader;

            public Vector2Int dimensions;

            public float outlineWidth;
            public Color outlineColor;

            public TextureHandle ping;
            public TextureHandle pong;
            public TextureHandle output;
            public TextureHandle colorTexture;
        }

        Material      seedMaterial;
        ComputeShader fillShader;
        ComputeShader composeShader;
        JFASettings   settings;

        RenderTextureDescriptor pingPongTextureDescriptor;
        RenderTextureDescriptor outputTextureDescriptor;

        RenderTextureDescriptor debugTextureDescriptor;

        static readonly int stepProperty       = Shader.PropertyToID("Step");
        static readonly int dimensionsProperty = Shader.PropertyToID("Dimensions");

        static readonly int inputProperty  = Shader.PropertyToID("Input");
        static readonly int outputProperty = Shader.PropertyToID("Output");

        static readonly int colorTextureProperty = Shader.PropertyToID("ColorTexture");

        static readonly int outlineWidthProperty = Shader.PropertyToID("OutlineWidth");
        static readonly int outlineColorProperty = Shader.PropertyToID("OutlineColor");

        public JFARenderPass(Material seedMaterial, ComputeShader fillShader, ComputeShader composeShader, JFASettings settings) {
            this.seedMaterial  = seedMaterial;
            this.fillShader    = fillShader;
            this.composeShader = composeShader;
            this.settings      = settings;

            pingPongTextureDescriptor = new RenderTextureDescriptor(Screen.width, Screen.height, RenderTextureFormat.RGHalf, 0, 0, RenderTextureReadWrite.Linear);
            pingPongTextureDescriptor.enableRandomWrite = true;

            outputTextureDescriptor = new RenderTextureDescriptor(Screen.width, Screen.height, RenderTextureFormat.ARGBHalf, 0, 0);
            outputTextureDescriptor.enableRandomWrite = true;
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData) {
            UniversalRenderingData renderingData = frameData.Get<UniversalRenderingData>();
            UniversalResourceData resourceData = frameData.Get<UniversalResourceData>();
            UniversalCameraData cameraData = frameData.Get<UniversalCameraData>();
            UniversalLightData lightData = frameData.Get<UniversalLightData>();

            if (resourceData.isActiveTargetBackBuffer) {
                return;
            }

            pingPongTextureDescriptor.width  = cameraData.cameraTargetDescriptor.width;
            pingPongTextureDescriptor.height = cameraData.cameraTargetDescriptor.height;
            outputTextureDescriptor.width    = cameraData.cameraTargetDescriptor.width;
            outputTextureDescriptor.height   = cameraData.cameraTargetDescriptor.height;

            ShaderTagId[] shaderTags = new ShaderTagId[] {
                new("UniversalForwardOnly"),
                new("UniversalForward"),
                new("SRPDefaultUnlit"),
                new("LightweightForward")
            };

            RendererListDesc rendererListDesc = new(shaderTags, renderingData.cullResults, cameraData.camera) {
                layerMask        = settings.layerMask,
                renderQueueRange = RenderQueueRange.all,
                overrideMaterial = seedMaterial,
            };

            RendererListHandle rendererList = renderGraph.CreateRendererList(rendererListDesc);

            TextureHandle pingTexture = UniversalRenderer.CreateRenderGraphTexture(renderGraph, pingPongTextureDescriptor, "JFA Ping", false);
            TextureHandle pongTexture = UniversalRenderer.CreateRenderGraphTexture(renderGraph, pingPongTextureDescriptor, "JFA Pong", false);

            TextureHandle outputTexture = UniversalRenderer.CreateRenderGraphTexture(renderGraph, outputTextureDescriptor, "JFA Output", false);

            TextureHandle colorTexture = resourceData.activeColorTexture;

            if (!pingTexture.IsValid() || !pongTexture.IsValid() || !outputTexture.IsValid() || !colorTexture.IsValid()) {
                return;
            }

            using (IRasterRenderGraphBuilder builder = renderGraph.AddRasterRenderPass("JFA Seed", out SeedPassData data)) {
                data.rendererList = rendererList;

                builder.UseRendererList(rendererList);
                builder.SetRenderAttachment(pingTexture, 0);
                builder.SetRenderAttachmentDepth(resourceData.activeDepthTexture, AccessFlags.ReadWrite);

                builder.SetRenderFunc<SeedPassData>(ExecuteSeedPass);
            }

            using (IComputeRenderGraphBuilder builder = renderGraph.AddComputePass("JFA Fill", out FillPassData data)) {
                data.fillShader    = fillShader;
                data.composeShader = composeShader;
                data.dimensions    = new Vector2Int(cameraData.cameraTargetDescriptor.width, cameraData.cameraTargetDescriptor.height);
                data.outlineWidth  = settings.outlineWidth;
                data.outlineColor  = settings.outlineColor;
                data.ping          = pingTexture;
                data.pong          = pongTexture;
                data.output        = outputTexture;
                data.colorTexture  = colorTexture;

                builder.UseTexture(pingTexture,   AccessFlags.ReadWrite);
                builder.UseTexture(pongTexture,   AccessFlags.ReadWrite);
                builder.UseTexture(outputTexture, AccessFlags.WriteAll);
                builder.UseTexture(colorTexture,  AccessFlags.Read);

                builder.SetRenderFunc<FillPassData>(ExecuteFillPass);
            }

            renderGraph.AddCopyPass(outputTexture, colorTexture);
        }

        static void ExecuteSeedPass(SeedPassData data, RasterGraphContext context) {
            context.cmd.ClearRenderTarget(RTClearFlags.Color, new Vector4(float.PositiveInfinity, float.PositiveInfinity, 0, 0), 1, 0);
            context.cmd.DrawRendererList(data.rendererList);
        }
        
        static void ExecuteFillPass(FillPassData data, ComputeGraphContext context) {
            int fillKernelIndex = data.fillShader.FindKernel("CSMain");

            context.cmd.SetComputeIntParams(data.fillShader, dimensionsProperty, data.dimensions.x, data.dimensions.y);

            context.cmd.SetComputeTextureParam(data.fillShader, fillKernelIndex, inputProperty,  data.ping);
            context.cmd.SetComputeTextureParam(data.fillShader, fillKernelIndex, outputProperty, data.pong);

            data.fillShader.GetKernelThreadGroupSizes(fillKernelIndex, out uint groupSizeX, out uint groupSizeY, out uint groupSizeZ);
            int threadGroupsX = Mathf.CeilToInt((float)data.dimensions.x / groupSizeX);
            int threadGroupsY = Mathf.CeilToInt((float)data.dimensions.y / groupSizeY);

            int n = Mathf.CeilToInt(data.outlineWidth); //  Mathf.Max(data.dimensions.x, data.dimensions.y);
            int k = (int)Mathf.Log((float)n - 1, 2);

            for (int i = 0; i <= k; i++) {
                int step = 1 << (k - i);
                context.cmd.SetComputeIntParam(data.fillShader, stepProperty, step);
                context.cmd.SetComputeTextureParam(data.fillShader, fillKernelIndex, inputProperty,  (i & 1) == 0 ? data.ping : data.pong);
                context.cmd.SetComputeTextureParam(data.fillShader, fillKernelIndex, outputProperty, (i & 1) == 0 ? data.pong : data.ping);

                context.cmd.DispatchCompute(data.fillShader, fillKernelIndex, threadGroupsX, threadGroupsY, 1);
            }

            int composeKernelIndex = data.composeShader.FindKernel("CSMain");

            context.cmd.SetComputeIntParams(data.composeShader, dimensionsProperty, data.dimensions.x, data.dimensions.y);

            context.cmd.SetComputeFloatParam( data.composeShader, outlineWidthProperty, data.outlineWidth);
            context.cmd.SetComputeVectorParam(data.composeShader, outlineColorProperty, data.outlineColor);
            
            context.cmd.SetComputeTextureParam(data.composeShader, composeKernelIndex, colorTextureProperty,  data.colorTexture);
            context.cmd.SetComputeTextureParam(data.composeShader, composeKernelIndex, inputProperty,  (k & 1) == 0 ? data.pong : data.ping);
            context.cmd.SetComputeTextureParam(data.composeShader, composeKernelIndex, outputProperty, data.output);

            context.cmd.DispatchCompute(data.composeShader, composeKernelIndex, threadGroupsX, threadGroupsY, 1);
        }
    }
}

