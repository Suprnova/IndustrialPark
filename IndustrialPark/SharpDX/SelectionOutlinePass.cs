using IndustrialPark.RenderData;
using SharpDX;
using System.Collections.Generic;

namespace IndustrialPark;

/// <summary>
/// Handles offscreen selection-mask rendering and fullscreen outline post-processing.
/// </summary>
public sealed class SelectionOutlinePass
{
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

        var device = renderer.device;
        var context = device.DeviceContext;
        try
        {
            device.SetSelectionMaskTarget();
            device.SelectionMaskMode = true;

            device.SetFillModeSolid();
            device.SetCullModeDefault();
            device.ApplyRasterState();
            device.SetDefaultDepthState();
            device.SetBlendStateAlphaBlend();
            device.UpdateAllStates();

            IsDrawingSelectionMask = true;
            for (int i = 0; i < assets.Count; i++)
                assets[i].Draw(renderer);
            IsDrawingSelectionMask = false;
            device.SelectionMaskMode = false;

            device.SetDefaultTargers();

            device.SetCullModeNone();
            device.SetFillModeDefault();
            device.ApplyRasterState();
            device.SetDepthStateNone();
            device.SetBlendStateAlphaBlend();
            device.UpdateAllStates();

            renderer.outlineBuffer.UpdateValue(new OutlineRenderData()
            {
                Color = new Vector4(renderer.selectedColor.X, renderer.selectedColor.Y, renderer.selectedColor.Z, 1f),
                Settings = new Vector4(SelectionOutlineThickness, 0, 0, 0)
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
        finally
        {
            IsDrawingSelectionMask = false;
            device.SelectionMaskMode = false;
            device.InvalidatePipelineStateCache();
            device.SetPixelShaderResource(0, null);
            device.SetDefaultTargers();
            device.SetCullModeNone();
            device.SetFillModeDefault();
            device.ApplyRasterState();
            device.SetDefaultDepthState();
            device.SetBlendStateAlphaBlend();
            device.UpdateAllStates();
        }
    }
}
