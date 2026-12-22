using IndustrialPark.Assets;
using IndustrialPark.RenderData;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Windows.Forms;

namespace IndustrialPark;

public partial class SharpRenderer
{
    private static readonly FrameStepCoordinator DefaultFrameStepCoordinator = new();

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

    private static bool IsWindowPaused(Control control)
    {
        if (control == null || control.IsDisposed)
            return true;

        Form form = control.FindForm();
        return ShouldPauseRendering(form?.WindowState, control.Visible, control.ClientSize);
    }

    private bool ShouldPauseRendering(Control control)
    {
        if (control == null || control.IsDisposed)
            return true;

        Form form = control.FindForm();
        return ShouldPauseRendering(form?.WindowState, control.Visible, control.ClientSize, IsOccluded, IsDeviceLost);
    }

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
            if (stopwatch.IsRunning)
                stopwatch.Reset();
            return PresentOutcome.Presented;
        }

        if (!stopwatch.IsRunning)
        {
            stopwatch.Start(); // Start the stopwatch for the first frame
        }

        // Resizing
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
            if (stopwatch.IsRunning)
                stopwatch.Reset();
            return PresentOutcome.Presented;
        }

        // Calculate the time elapsed since the last frame
        float elapsedSeconds = Convert.ToSingle(stopwatch.Elapsed.TotalSeconds);
        stopwatch.Restart(); // Restart the stopwatch for the next frame

        // Calculate the scaling factor
        TransformScaleFactor = elapsedSeconds / TARGET_FRAME_TIME;

        // Movement preview advances by real time, measured in 60 fps frames. Long pauses (e.g. a dialog box) are capped so objects don't jump ahead.
        double movementPreviewFrames = Math.Min(elapsedSeconds, MAX_MOVEMENT_PREVIEW_STEP) / TARGET_FRAME_TIME;

        viewportHost?.ProcessKeyboardInput();
        Camera.Update();

        sharpFPS.Update();

        device.Clear(backgroundColor);
#if DEBUG
        TotalDrawCalls = 0;
        TotalVerticesDrawn = 0;
        TotalObjectsDrawn = 0;
        TotalAtomicsDrawn = 0;
        debugSelectedObjects.Clear();
#endif

        SceneFogState? activeFog = ActiveFogState ?? SceneState.ActiveFogState;
        float effectiveFarPlane = SharpCamera.ResolveEffectiveFarPlane(Camera.FarPlane, activeFog, Visibility.FogHidden);

        frameLighting = _shaderPipeline.UpdateFrameLighting(activeFog, Visibility.FogHidden, SceneState.ActiveLightKitState, Visibility.LightKitHidden);

        try
        {
            if (isDrawingUI)
            {
                PrepareUiFrameState();
                viewProjection = Matrix.OrthoOffCenterRH(0, 640, -480, 0, -Camera.FarPlane, Camera.FarPlane);

                _uiAssets.Clear();
                foreach (IAssetRenderAdapter a in Assets.GetRenderAdaptersSnapshot())
                    if (a.IsUI && a.ShouldDraw(this))
                        _uiAssets.Add(new UiRenderEntry(a, a.UiSortZ, _uiAssets.Count));

                RenderPassSorting.SortUiEntries(_uiAssets);
                for (int i = 0; i < _uiAssets.Count; i++)
                    _uiAssets[i].Adapter.Draw(this);
            }
            else
            {
                StepFlySession();

                Camera.GetViewProjectionAndFrustum(effectiveFarPlane, out viewProjection, out frustum);

                device.SetFillModeDefault();
                WidgetAlpha = 0.5f;

                _visibleAssets.Clear();
                _skyDomes.Clear();
                foreach (IAssetRenderAdapter a in Assets.GetRenderAdaptersSnapshot())
                {
                    if (a.ShouldDraw(this))
                    {
                        _visibleAssets.Add(a);
                        if (a.SkyDomeOrder != null)
                            RenderPassSorting.InsertSkyDome(_skyDomes, a);
                    }
                    if (EntityRenderAdapter.MovementPreview)
                        a.UpdateMovementPreview(movementPreviewFrames);
                }

                DrawSkyDomes(_skyDomes);

                _jspNodes.Clear();
                _invisibleJspNodes.Clear();
                var jspAdaptersSnapshot = Assets.GetJspRenderAdaptersSnapshot();
                foreach (var jspAdapter in jspAdaptersSnapshot)
                {
                    var a = jspAdapter.JspAsset;
                    if (!jspAdapter.ShouldDraw(this))
                        continue;

                    var model = jspAdapter.ResolveModel(GpuResources);
                    var nodeInfos = jspAdapter.ResolveNodeInfos(Assets);
                    if (a.assetType == AssetType.JSP &&
                        model != null && nodeInfos != null && nodeInfos.Length == model.meshList.Count)
                    {
#if DEBUG
                        TotalObjectsDrawn++;
#endif
                        for (int i = model.meshList.Count - 1; i >= 0; i--)
                        {
                            if (model.meshList[i] == null)
                                continue;
                            if (!ShouldDrawAtomic(ref frustum, model.atomicBounds, i, a.isSelected))
                                continue;
                            var nodes = RenderWareModelFile.IsInvisibleAtomic(a.DontDrawMeshNumber, i) ? _invisibleJspNodes : _jspNodes;
                            nodes.Add(new JspRenderNode(a, i, nodeInfos, nodes.Count, jspAdapter, model));
                        }
                    }
                    else
                        jspAdapter.Draw(this);
                }

                SortJspNodes(_jspNodes);
                DrawJspSortPass(_jspNodes, secondPass: false);

                _transparentAssets.Clear();
                _widgetAssets.Clear();

                for (int i = 0; i < _visibleAssets.Count; i++)
                {
                    IAssetRenderAdapter a = _visibleAssets[i];
                    if (a.SkyDomeOrder != null)
                        continue;
                    if (a.IsWidget)
                        _widgetAssets.Add(new TransparentAdapterEntry(a, RenderPassSorting.GetWidgetDistance(a, Camera.Position)));
                    else
                        DrawOpaqueParts(a, _transparentAssets);
                }

                DrawJspSortPass(_jspNodes, secondPass: true);

                RenderPassSorting.SortTransparentAdapterEntries(_transparentAssets);
                for (int i = 0; i < _transparentAssets.Count; i++)
                    DrawInPass(_transparentAssets[i].Adapter, _transparentAssets[i].Pass);

                DrawJspSortPass(_invisibleJspNodes, secondPass: null);

                RenderPassSorting.SortTransparentAdapterEntries(_widgetAssets);
                DrawWidgetAssets(_widgetAssets);

                if (showSelectionOutline)
                {
                    _selectedOutlineAssets.Clear();
                    foreach (var jspAdapter in jspAdaptersSnapshot)
                        if (jspAdapter.IsSelected)
                            _selectedOutlineAssets.Add(jspAdapter);
                    for (int i = 0; i < _visibleAssets.Count; i++)
                        if (_visibleAssets[i].IsSelected)
                            _selectedOutlineAssets.Add(_visibleAssets[i]);
                    if (_selectedOutlineAssets.Count > 0)
                        DrawSelectionOutline(_selectedOutlineAssets);
                }
            }
        }
        finally
        {
            _jspNodes.Clear();
            _invisibleJspNodes.Clear();
            _visibleAssets.Clear();
            _skyDomes.Clear();
            _transparentAssets.Clear();
            _widgetAssets.Clear();
            _uiAssets.Clear();
            _selectedOutlineAssets.Clear();
        }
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
        device.SetCullModeNone();
        device.ApplyRasterState();
        device.SetBlendStateAlphaBlend();
        device.UpdateAllStates();

        RenderViewportOverlays();

        return device.Present();
    }

    /// <summary>Draws the opaque parts of an asset and adds the others to <paramref name="blendedParts"/>.</summary>
    internal void DrawOpaqueParts(IAssetRenderAdapter adapter, List<TransparentAdapterEntry> blendedParts)
    {
        const ulong opaque = 1UL << DrawPasses.Opaque;
        ulong passes = adapter.GetDrawPasses(this);
        if (passes == opaque || (passes == 0 && !adapter.SpecialBlendMode(this)))
        {
            adapter.Draw(this);
            return;
        }

        float depth = adapter.GetCameraDepth(Camera.Position, Camera.Forward);
        if (passes == 0)
        {
            blendedParts.Add(new TransparentAdapterEntry(adapter, depth));
            return;
        }

        if ((passes & opaque) != 0)
            DrawInPass(adapter, DrawPasses.Opaque);
        for (ulong blended = passes & ~opaque; blended != 0; blended &= blended - 1)
            blendedParts.Add(new TransparentAdapterEntry(adapter, depth, BitOperations.TrailingZeroCount(blended)));
    }

    internal void DrawSkyDomes(List<IAssetRenderAdapter> skyDomes)
    {
        if (skyDomes.Count == 0)
            return;

        device.IgnoreDepth = true;
        try
        {
            foreach (IAssetRenderAdapter skyDome in skyDomes)
                skyDome.Draw(this);
        }
        finally
        {
            device.IgnoreDepth = false;
            device.ApplyDepthState();
        }
    }

    /// <param name="secondPass">Which of the two sort passes to draw, or <see langword="null"/> to draw all nodes.</param>
    internal void DrawJspSortPass(IReadOnlyList<JspRenderNode> nodes, bool? secondPass)
    {
        if (nodes == null || nodes.Count == 0)
            return;

        bool passStarted = false;
        RenderWareModelFile.JspPassState passState = default;

        try
        {
            for (int i = 0; i < nodes.Count; i++)
            {
                var node = nodes[i];
                bool matchesPass = secondPass is not bool second ||
                    node.NodeInfos[node.AtomicIndex].sortOrder >= 2 == second;
                if (!matchesPass || node.Adapter == null || node.Model == null)
                    continue;

                if (!passStarted)
                {
                    passState = RenderWareModelFile.BeginJspPass(this, Matrix.Identity);
                    passStarted = true;
                }

                node.Adapter.DrawNodeInPass(this, node.Model, node.AtomicIndex, node.NodeInfos, ref passState);
            }
        }
        finally
        {
            if (passStarted)
                RenderWareModelFile.EndJspPass(this);
        }
    }

    internal void RenderViewportOverlays()
    {
        if (viewportHost == null)
            return;

        viewportHost.RenderOverlays(this);
        if (viewportHost.OverlaysMutateUntrackedPipelineState)
            device?.InvalidatePipelineStateCache();
    }

    internal void PrepareUiFrameState()
    {
        device.SetFillModeDefault();
        device.SetCullModeNone();
        device.ApplyRasterState();
        device.SetDefaultDepthState();
        device.SetBlendStateAlphaBlend();
        device.SetDefaultSamplerState();
        device.UpdateAllStates();
    }

    internal void DrawWidgetAssets(List<TransparentAdapterEntry> widgetAssets)
    {
        if (widgetAssets == null || widgetAssets.Count == 0)
            return;

        if (WireframeWidgets)
        {
            bool hasSelected = false;
            for (int i = 0; i < widgetAssets.Count; i++)
            {
                if (widgetAssets[i].Adapter.IsSelected)
                {
                    hasSelected = true;
                    break;
                }
            }

            if (hasSelected)
            {
                WidgetAlpha = 0.4f;
                device.SetFillModeSolid();
                _widgetRenderer.BeginWidgetPass(this);
                try
                {
                    for (int i = 0; i < widgetAssets.Count; i++)
                    {
                        IAssetRenderAdapter a = widgetAssets[i].Adapter;
                        if (a.IsSelected)
                            a.Draw(this);
                    }
                }
                finally
                {
                    _widgetRenderer.EndWidgetPass();
                    device.SetFillModeDefault();
                    device.SetDefaultDepthState();
                }
            }

            WidgetAlpha = 0.9f;
            device.SetFillModeWireframe();
            _widgetRenderer.DrawingWidgetWireframe = true;
            _widgetRenderer.BeginWidgetPass(this);
            try
            {
                for (int i = 0; i < widgetAssets.Count; i++)
                    widgetAssets[i].Adapter.Draw(this);
            }
            finally
            {
                _widgetRenderer.EndWidgetPass();
                _widgetRenderer.DrawingWidgetWireframe = false;
                device.SetFillModeDefault();
                device.SetDefaultDepthState();
            }
        }
        else
        {
            WidgetAlpha = 0.3f;
            _widgetRenderer.BeginWidgetPass(this);
            try
            {
                for (int i = 0; i < widgetAssets.Count; i++)
                    widgetAssets[i].Adapter.Draw(this);
            }
            finally
            {
                _widgetRenderer.EndWidgetPass();
                device.SetFillModeDefault();
                device.SetDefaultDepthState();
            }
        }
    }

    /// <summary>
    /// Advances rendering by at most one frame when invoked from WinForms Application.Idle.
    /// Returns null when rendering is permanently stopped (disposed or device lost),
    /// 0 when ready to render again immediately on the next idle iteration, or a positive
    /// millisecond delay to schedule the wakeup timer without busy-waiting.
    /// </summary>
    public int? StepFrame(Control control)
    {
        bool occluded = IsOccluded;
        var callbacks = new RendererFrameStepCallbacks(this, control);
        int? result = DefaultFrameStepCoordinator.Step(
            isDisposed: disposed,
            hasDeviceOrRecoveryOverride: device != null || RecoveryAttemptOverride != null,
            isWindowPaused: IsWindowPaused(control),
            recoveryState: ref _recoveryState,
            isOccluded: ref occluded,
            lastRecoveryAttemptTimestamp: ref _lastRecoveryAttemptTimestamp,
            lastOcclusionProbeTimestamp: ref _lastOcclusionProbeTimestamp,
            callbacks: in callbacks);
        IsOccluded = occluded;
        return result;
    }

    private readonly struct RendererFrameStepCallbacks : IFrameStepCallbacks
    {
        private readonly SharpRenderer _renderer;
        private readonly Control _control;

        public RendererFrameStepCallbacks(SharpRenderer renderer, Control control)
        {
            _renderer = renderer;
            _control = control;
        }

        public void ResetStopwatch() => _renderer.ResetStopwatchIfRunning();

        public bool TryRecoverDevice() => _renderer.TryRecoverDevice();

        public void OnRecoveryStateChanged(DeviceRecoverySnapshot recoveryState) =>
            _renderer.RecoveryStateChanged?.Invoke(recoveryState);

        public PresentOutcome TestPresent() => _renderer.device.TestPresent();

        public PresentOutcome RenderFrame() => _renderer.MainLoop(_control.ClientSize);

        public void HandleDeviceLoss(DxgiDeviceLossKind kind) => _renderer.HandleDeviceLoss(kind);
    }

    private void ResetStopwatchIfRunning()
    {
        if (stopwatch != null && stopwatch.IsRunning)
            stopwatch.Reset();
    }

    internal void StepFlySession()
    {
        var mode = flySessionMode;
        if (mode == FlySessionMode.None)
            return;

        var editor = flyToPlay;
        if (!IsFlyEditorAlive(editor))
        {
            StopFly();
            return;
        }

        if (mode == FlySessionMode.Recording)
            editor.Record();
        else if (mode == FlySessionMode.Playing)
            editor.Play();
    }
}
