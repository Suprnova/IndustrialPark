using IndustrialPark.RenderData;
using SharpDX;
using System;
using System.Collections.Generic;

namespace IndustrialPark;

/// <summary>
/// Handles offscreen selection-mask rendering and fullscreen outline post-processing.
/// </summary>
public sealed class SelectionOutlinePass
{
    internal interface IOutlineBackend
    {
        bool SelectionMaskMode { set; }
        void SetSelectionMaskTarget();
        void SetDefaultTargets();
        void SetFillModeSolid();
        void SetFillModeDefault();
        void SetCullModeDefault();
        void SetCullModeNone();
        void ApplyRasterState();
        void SetDefaultDepthState();
        void SetDepthStateNone();
        void SetBlendStateAlphaBlend();
        void UpdateAllStates();
        void InvalidatePipelineStateCache();
        void ClearOutlineShaderResource();
        void DrawFullscreenOutline(int thickness);
    }

    private sealed class SharpRendererOutlineBackend : IOutlineBackend
    {
        private readonly SharpRenderer renderer;
        private readonly SharpDevice device;

        public SharpRendererOutlineBackend(SharpRenderer renderer)
        {
            this.renderer = renderer;
            device = renderer.device;
        }

        public bool SelectionMaskMode
        {
            set => device.SelectionMaskMode = value;
        }

        public void SetSelectionMaskTarget() => device.SetSelectionMaskTarget();
        public void SetDefaultTargets() => device.SetDefaultTargers();
        public void SetFillModeSolid() => device.SetFillModeSolid();
        public void SetFillModeDefault() => device.SetFillModeDefault();
        public void SetCullModeDefault() => device.SetCullModeDefault();
        public void SetCullModeNone() => device.SetCullModeNone();
        public void ApplyRasterState() => device.ApplyRasterState();
        public void SetDefaultDepthState() => device.SetDefaultDepthState();
        public void SetDepthStateNone() => device.SetDepthStateNone();
        public void SetBlendStateAlphaBlend() => device.SetBlendStateAlphaBlend();
        public void UpdateAllStates() => device.UpdateAllStates();
        public void InvalidatePipelineStateCache() => device.InvalidatePipelineStateCache();
        public void ClearOutlineShaderResource() => device.SetPixelShaderResource(0, null);

        public void DrawFullscreenOutline(int thickness)
        {
            var context = device.DeviceContext;
            renderer.outlineBuffer.UpdateValue(new OutlineRenderData()
            {
                Color = new Vector4(renderer.selectedColor.X, renderer.selectedColor.Y, renderer.selectedColor.Z, 1f),
                Settings = new Vector4(thickness, 0, 0, 0)
            });

            device.InvalidatePipelineStateCache();
            context.InputAssembler.InputLayout = null;
            context.InputAssembler.PrimitiveTopology = SharpDX.Direct3D.PrimitiveTopology.TriangleList;
            context.VertexShader.Set(renderer.outlineVertexShader);
            context.PixelShader.Set(renderer.outlinePixelShader);
            context.GeometryShader.Set(null);
            context.DomainShader.Set(null);
            context.HullShader.Set(null);
            context.PixelShader.SetConstantBuffer(0, renderer.outlineBuffer.Buffer);
            context.PixelShader.SetShaderResource(0, device.SelectionMaskResourceView);

            context.Draw(3, 0);
        }
    }

    public bool ShowSelectionOutline = true;

    /// <summary>
    /// True while selected assets are being drawn into the selection mask, so they can skip drawing extras (e.g. debug bounding boxes) that shouldn't be outlined.
    /// </summary>
    public bool IsDrawingSelectionMask { get; private set; }

    public int SelectionOutlineThickness = 2;

    /// <summary>
    /// Draws the selected assets into an offscreen mask, then draws an outline around the mask onto the back buffer.
    /// </summary>
    public void Draw(SharpRenderer renderer, IReadOnlyList<IAssetRenderAdapter> assets)
    {
        if (assets == null || assets.Count == 0)
            return;

        Draw(new SharpRendererOutlineBackend(renderer), assets, asset => asset.Draw(renderer));
    }

    internal void Draw(IOutlineBackend backend, IReadOnlyList<IAssetRenderAdapter> assets, Action<IAssetRenderAdapter> drawAsset)
    {
        if (assets == null || assets.Count == 0)
            return;

        try
        {
            backend.SetSelectionMaskTarget();
            backend.SelectionMaskMode = true;

            backend.SetFillModeSolid();
            backend.SetCullModeDefault();
            backend.ApplyRasterState();
            backend.SetDefaultDepthState();
            backend.SetBlendStateAlphaBlend();
            backend.UpdateAllStates();

            IsDrawingSelectionMask = true;
            for (int i = 0; i < assets.Count; i++)
                drawAsset(assets[i]);
            IsDrawingSelectionMask = false;
            backend.SelectionMaskMode = false;

            backend.SetDefaultTargets();

            backend.SetCullModeNone();
            backend.SetFillModeSolid();
            backend.ApplyRasterState();
            backend.SetDepthStateNone();
            backend.SetBlendStateAlphaBlend();
            backend.UpdateAllStates();

            backend.DrawFullscreenOutline(SelectionOutlineThickness);
        }
        finally
        {
            IsDrawingSelectionMask = false;
            backend.SelectionMaskMode = false;
            backend.InvalidatePipelineStateCache();
            backend.ClearOutlineShaderResource();
            backend.SetDefaultTargets();
            backend.SetCullModeNone();
            backend.SetFillModeDefault();
            backend.ApplyRasterState();
            backend.SetDefaultDepthState();
            backend.SetBlendStateAlphaBlend();
            backend.UpdateAllStates();
        }
    }
}
