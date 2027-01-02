using IndustrialPark.Rendering.RenderData;
using SharpDX;
using SharpDX.Direct3D;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;
using Buffer11 = SharpDX.Direct3D11.Buffer;

namespace IndustrialPark.Rendering;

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
        void ClearOutlineShaderResource();
        void DrawFullscreenOutline(int thickness);
    }

    private sealed class SharpRendererOutlineBackend : IOutlineBackend
    {
        private readonly SharpRenderer renderer;

        public SharpRendererOutlineBackend(SharpRenderer renderer)
        {
            this.renderer = renderer;
        }

        private SharpDevice Device => renderer.device;

        public bool SelectionMaskMode
        {
            set => Device.SelectionMaskMode = value;
        }

        public void SetSelectionMaskTarget() => Device.SetSelectionMaskTarget();
        public void SetDefaultTargets() => Device.SetDefaultTargers();
        public void SetFillModeSolid() => Device.SetFillModeSolid();
        public void SetFillModeDefault() => Device.SetFillModeDefault();
        public void SetCullModeDefault() => Device.SetCullModeDefault();
        public void SetCullModeNone() => Device.SetCullModeNone();
        public void ApplyRasterState() => Device.ApplyRasterState();
        public void SetDefaultDepthState() => Device.SetDefaultDepthState();
        public void SetDepthStateNone() => Device.SetDepthStateNone();
        public void SetBlendStateAlphaBlend() => Device.SetBlendStateAlphaBlend();
        public void UpdateAllStates() => Device.UpdateAllStates();
        public void ClearOutlineShaderResource() => SelectionOutlinePass.ClearOutlineShaderResource(Device);

        public void DrawFullscreenOutline(int thickness)
        {
            var device = Device;
            var context = device.DeviceContext;
            renderer.outlineBuffer.UpdateValue(new OutlineRenderData()
            {
                Color = new Vector4(renderer.selectedColor.X, renderer.selectedColor.Y, renderer.selectedColor.Z, 1f),
                Settings = new Vector4(thickness, 0, 0, 0)
            });

            BindFullscreenOutlineState(
                device,
                renderer.outlineVertexShader,
                renderer.outlinePixelShader,
                renderer.outlineBuffer.Buffer,
                device.SelectionMaskResourceView);

            context.Draw(3, 0);
        }
    }

    internal static void BindFullscreenOutlineState(
        SharpDevice device,
        VertexShader vertexShader,
        PixelShader pixelShader,
        Buffer11 outlineConstantBuffer,
        ShaderResourceView selectionMaskResourceView)
    {
        device.SetInputLayout(null);
        device.SetPrimitiveTopology(PrimitiveTopology.TriangleList);
        device.SetVertexShader(vertexShader);
        device.SetPixelShader(pixelShader);
        device.SetGeometryShader(null);
        device.SetDomainShader(null);
        device.SetHullShader(null);
        device.SetPixelShaderConstantBuffer(0, outlineConstantBuffer);
        device.SetPixelShaderResource(0, selectionMaskResourceView);
    }

    internal static void ClearOutlineShaderResource(SharpDevice device) =>
        device.SetPixelShaderResource(0, null);

    private SharpRenderer cachedRenderer;
    private IOutlineBackend cachedBackend;

    internal Func<SharpRenderer, IOutlineBackend> BackendFactory { get; set; }

    public bool ShowSelectionOutline = true;

    /// <summary>
    /// True while selected assets are being drawn into the selection mask, so they can skip drawing extras (e.g. debug bounding boxes) that shouldn't be outlined.
    /// </summary>
    public bool IsDrawingSelectionMask { get; private set; }

    public int SelectionOutlineThickness = 2;

    internal IOutlineBackend GetOrCreateBackend(SharpRenderer renderer)
    {
        if (cachedBackend == null || !ReferenceEquals(cachedRenderer, renderer))
        {
            cachedRenderer = renderer;
            cachedBackend = BackendFactory != null
                ? BackendFactory(renderer)
                : new SharpRendererOutlineBackend(renderer);
        }

        return cachedBackend;
    }

    /// <summary>
    /// Draws the selected assets into an offscreen mask, then draws an outline around the mask onto the back buffer.
    /// </summary>
    public void Draw(SharpRenderer renderer, IReadOnlyList<IAssetRenderAdapter> assets)
    {
        if (assets == null || assets.Count == 0)
            return;

        DrawCore(GetOrCreateBackend(renderer), assets, renderer, drawAsset: null);
    }

    internal void Draw(IOutlineBackend backend, IReadOnlyList<IAssetRenderAdapter> assets, Action<IAssetRenderAdapter> drawAsset) =>
        DrawCore(backend, assets, renderer: null, drawAsset);

    private void DrawCore(IOutlineBackend backend, IReadOnlyList<IAssetRenderAdapter> assets, SharpRenderer renderer, Action<IAssetRenderAdapter> drawAsset)
    {
        if (assets == null || assets.Count == 0)
            return;

        bool defaultTargetsRestored = false;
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
            if (drawAsset != null)
            {
                for (int i = 0; i < assets.Count; i++)
                    drawAsset(assets[i]);
            }
            else
            {
                for (int i = 0; i < assets.Count; i++)
                    assets[i].Draw(renderer);
            }
            IsDrawingSelectionMask = false;
            backend.SelectionMaskMode = false;

            backend.SetDefaultTargets();
            defaultTargetsRestored = true;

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
            backend.ClearOutlineShaderResource();
            if (!defaultTargetsRestored)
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
