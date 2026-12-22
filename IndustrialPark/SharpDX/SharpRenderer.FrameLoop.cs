using IndustrialPark.Assets;
using IndustrialPark.RenderData;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace IndustrialPark;

public partial class SharpRenderer
{
    public readonly record struct JspRenderNode(
        AssetJSP Asset,
        int AtomicIndex,
        xJSPNodeInfo[] NodeInfos,
        int Sequence,
        JspRenderAdapter Adapter = null,
        RenderWareModelFile Model = null);
    public readonly record struct TransparentRenderEntry(IRenderableAsset Asset, float Depth);

    /// <param name="Pass">The one pass of <paramref name="Adapter"/>'s to draw, or <see langword="null"/> to draw it whole.</param>
    public readonly record struct TransparentAdapterEntry(IAssetRenderAdapter Adapter, float Depth, int? Pass = null);

    /// <summary>The pass that model parts must belong to to be drawn, or <see langword="null"/> while drawing all of them.</summary>
    internal int? ActiveDrawPass { get; private set; }

    internal bool IsDrawingPass(int pass) => ActiveDrawPass is not int active || active == pass;

    internal void DrawInPass(IAssetRenderAdapter adapter, int? pass)
    {
        ActiveDrawPass = pass;
        try
        {
            adapter.Draw(this);
        }
        finally
        {
            ActiveDrawPass = null;
        }
    }

    public static void SortJspNodes(List<JspRenderNode> nodes) =>
        RenderPassSorting.SortJspNodes(nodes);

    public static bool ShouldDrawAtomic(
        ref BoundingFrustum frustum,
        IReadOnlyList<RenderWareModelFile.AtomicBounds> atomicBounds,
        int atomicIndex,
        bool isSelected) =>
        RenderPassSorting.ShouldDrawAtomic(ref frustum, atomicBounds, atomicIndex, isSelected);

    public static void SortTransparentEntries(List<TransparentRenderEntry> entries) =>
        RenderPassSorting.SortTransparentEntries(entries);

    public static bool ShouldPauseRendering(FormWindowState? windowState, bool controlVisible, System.Drawing.Size clientSize) =>
        RenderLoopPolicy.ShouldPauseRendering(windowState, controlVisible, clientSize);

    public static bool ShouldPauseRendering(
        FormWindowState? windowState,
        bool controlVisible,
        System.Drawing.Size clientSize,
        bool isOccluded,
        bool isDeviceLost) =>
        RenderLoopPolicy.ShouldPauseRendering(windowState, controlVisible, clientSize, isOccluded, isDeviceLost);

    internal static float ComputeSafeAspectRatio(int width, int height, float fallback = 1.0f) =>
        width > 0 && height > 0 ? (float)width / height : fallback;

    public static IOrderedEnumerable<(AssetJSP Asset, int AtomicIndex, xJSPNodeInfo[] NodeInfos)> OrderJspNodes(
        IEnumerable<(AssetJSP Asset, int AtomicIndex, xJSPNodeInfo[] NodeInfos)> nodes) =>
        RenderPassSorting.OrderJspNodes(nodes);

    /// <summary>
    /// Draws the selected assets into an offscreen mask, then draws an outline around the mask onto the back buffer.
    /// </summary>
    private void DrawSelectionOutline(List<IAssetRenderAdapter> assets) =>
        _selectionOutlinePass.Draw(this, assets);

    internal PresentOutcome MainLoop(System.Drawing.Size controlSize)
    {
        if (controlSize.Width <= 0 || controlSize.Height <= 0)
        {
            ResetStopwatchIfRunning();
            return PresentOutcome.Presented;
        }

        if (!stopwatch.IsRunning)
            stopwatch.Start();

        if (device.MustResize || !device.HasValidRenderTargets)
        {
            DxgiDeviceLossKind resizeLoss = device.Resize();
            if (resizeLoss != DxgiDeviceLossKind.None)
            {
                HandleDeviceLoss(resizeLoss);
                return resizeLoss == DxgiDeviceLossKind.DeviceReset
                    ? PresentOutcome.DeviceReset
                    : PresentOutcome.DeviceRemoved;
            }
            Camera.AspectRatio = ComputeSafeAspectRatio(controlSize.Width, controlSize.Height);
        }

        if (!device.HasValidRenderTargets)
        {
            ResetStopwatchIfRunning();
            return PresentOutcome.Presented;
        }

        float elapsedSeconds = Convert.ToSingle(stopwatch.Elapsed.TotalSeconds);
        stopwatch.Restart();

        TransformScaleFactor = elapsedSeconds / TARGET_FRAME_TIME;
        double movementPreviewFrames = Math.Min(elapsedSeconds, MAX_MOVEMENT_PREVIEW_STEP) / TARGET_FRAME_TIME;

        viewportHost?.ProcessKeyboardInput();
        Camera.Update();
        sharpFPS.Update();

        device.Clear(backgroundColor);
        ResetDebugCounters();

        SceneFogState? activeFog = ActiveFogState ?? SceneState.ActiveFogState;
        float effectiveFarPlane = SharpCamera.ResolveEffectiveFarPlane(Camera.FarPlane, activeFog, Visibility.FogHidden);
        frameLighting = _shaderPipeline.UpdateFrameLighting(activeFog, Visibility.FogHidden, SceneState.ActiveLightKitState, Visibility.LightKitHidden);

        _scenePassExecutor.ExecuteFrame(this, effectiveFarPlane, movementPreviewFrames);

        DrawDebugHud(elapsedSeconds);

        device.SetCullModeNone();
        device.ApplyRasterState();
        device.SetBlendStateAlphaBlend();
        device.UpdateAllStates();

        RenderViewportOverlays();

        return device.Present();
    }

    private void ResetDebugCounters()
    {
#if DEBUG
        TotalDrawCalls = 0;
        TotalVerticesDrawn = 0;
        TotalObjectsDrawn = 0;
        TotalAtomicsDrawn = 0;
        debugSelectedObjects.Clear();
#endif
    }

    private void DrawDebugHud(float elapsedSeconds)
    {
#if DEBUG
        device.Font.Begin();
        device.Font.DrawString($"Draw Calls: {TotalDrawCalls}", 0, 0);
        device.Font.DrawString($"Vertices: {TotalVerticesDrawn}", 0, 20);
        device.Font.DrawString($"Frame Time (ms): {elapsedSeconds * 1000}", 0, 40);
        device.Font.DrawString($"Objects: {TotalObjectsDrawn}", 0, 60);
        device.Font.DrawString($"Atomics: {TotalAtomicsDrawn}", 0, 80);
        for (int i = 0; i < debugSelectedObjects.Count; i++)
            device.Font.DrawString(debugSelectedObjects[i], 1000, i * 15);
        device.Font.End();
#endif
    }

    /// <summary>Draws the opaque parts of an asset and adds the others to <paramref name="blendedParts"/>.</summary>
    internal void DrawOpaqueParts(IAssetRenderAdapter adapter, List<TransparentAdapterEntry> blendedParts) =>
        _scenePassExecutor.DrawOpaqueParts(this, adapter, blendedParts);

    internal void DrawSkyDomes(List<IAssetRenderAdapter> skyDomes) =>
        _scenePassExecutor.DrawSkyDomes(this, skyDomes);

    /// <param name="secondPass">Which of the two sort passes to draw, or <see langword="null"/> to draw all nodes.</param>
    internal void DrawJspSortPass(IReadOnlyList<JspRenderNode> nodes, bool? secondPass) =>
        _scenePassExecutor.DrawJspSortPass(this, nodes, secondPass);

    internal void RenderViewportOverlays()
    {
        if (viewportHost == null)
            return;

        viewportHost.RenderOverlays(this);
        if (viewportHost.OverlaysMutateUntrackedPipelineState)
            device?.InvalidatePipelineStateCache();
    }

    internal void PrepareUiFrameState() =>
        _scenePassExecutor.PrepareUiFrameState(device);

    internal void DrawWidgetAssets(List<TransparentAdapterEntry> widgetAssets) =>
        _widgetRenderer.DrawWidgetAssets(this, widgetAssets);
}
