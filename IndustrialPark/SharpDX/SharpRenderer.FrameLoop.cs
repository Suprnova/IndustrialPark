using IndustrialPark.Assets;
using IndustrialPark.RenderData;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Diagnostics;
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
    public readonly record struct TransparentAdapterEntry(IAssetRenderAdapter Adapter, float Depth);
    private readonly record struct UiRenderEntry(IAssetRenderAdapter Adapter, float PositionZ, int Sequence);

    private static readonly IComparer<JspRenderNode> JspNodeComparer = Comparer<JspRenderNode>.Create(static (a, b) =>
    {
        ref readonly var nodeA = ref a.NodeInfos[a.AtomicIndex];
        ref readonly var nodeB = ref b.NodeInfos[b.AtomicIndex];
        int sortOrderComparison = nodeA.sortOrder.CompareTo(nodeB.sortOrder);
        if (sortOrderComparison != 0)
            return sortOrderComparison;
        int depthWriteComparison = nodeA.DisableZBufferWrite.CompareTo(nodeB.DisableZBufferWrite);
        if (depthWriteComparison != 0)
            return depthWriteComparison;
        return a.Sequence.CompareTo(b.Sequence);
    });

    private static readonly IComparer<TransparentRenderEntry> TransparentDepthComparer = Comparer<TransparentRenderEntry>.Create(static (a, b) =>
    {
        int depthComparison = b.Depth.CompareTo(a.Depth);
        if (depthComparison != 0)
            return depthComparison;
        return a.Asset.assetID.CompareTo(b.Asset.assetID);
    });

    private static readonly IComparer<TransparentAdapterEntry> TransparentAdapterDepthComparer = Comparer<TransparentAdapterEntry>.Create(static (a, b) =>
    {
        int depthComparison = b.Depth.CompareTo(a.Depth);
        if (depthComparison != 0)
            return depthComparison;
        return a.Adapter.AssetID.CompareTo(b.Adapter.AssetID);
    });

    private static readonly IComparer<UiRenderEntry> UiAssetComparer = Comparer<UiRenderEntry>.Create(static (a, b) =>
    {
        int zComparison = b.PositionZ.CompareTo(a.PositionZ);
        if (zComparison != 0)
            return zComparison;
        return a.Sequence.CompareTo(b.Sequence);
    });

    public static void SortJspNodes(List<JspRenderNode> nodes) => nodes.Sort(JspNodeComparer);

    public static bool ShouldDrawAtomic(
        ref BoundingFrustum frustum,
        IReadOnlyList<RenderWareModelFile.AtomicBounds> atomicBounds,
        int atomicIndex,
        bool isSelected)
    {
        if (isSelected)
            return true;
        if (atomicBounds == null || atomicIndex < 0 || atomicIndex >= atomicBounds.Count)
            return true;

        var bounds = atomicBounds[atomicIndex];
        if (!bounds.HasGeometry)
            return false;

        BoundingBox box = bounds.BoundingBox;
        return frustum.Intersects(ref box);
    }

    public static void SortTransparentEntries(List<TransparentRenderEntry> entries) => entries.Sort(TransparentDepthComparer);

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
        nodes.OrderBy(n => n.NodeInfos[n.AtomicIndex].sortOrder)
            .ThenBy(n => n.NodeInfos[n.AtomicIndex].DisableZBufferWrite);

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

                _uiAssets.Sort(UiAssetComparer);
                for (int i = 0; i < _uiAssets.Count; i++)
                    _uiAssets[i].Adapter.Draw(this);
            }
            else
            {
                StepFlySession();

                Camera.GetViewProjectionAndFrustum(effectiveFarPlane, out viewProjection, out frustum);

                device.SetFillModeDefault();
                WidgetAlpha = 0.5f;

                _jspNodes.Clear();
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
                            _jspNodes.Add(new JspRenderNode(a, i, nodeInfos, _jspNodes.Count, jspAdapter, model));
                        }
                    }
                    else
                        jspAdapter.Draw(this);
                }

                SortJspNodes(_jspNodes);
                DrawJspSortPass(_jspNodes, secondPass: false);

                _visibleAssets.Clear();
                foreach (IAssetRenderAdapter a in Assets.GetRenderAdaptersSnapshot())
                {
                    if (a.ShouldDraw(this))
                        _visibleAssets.Add(a);
                    if (EntityRenderAdapter.MovementPreview)
                        a.UpdateMovementPreview(movementPreviewFrames);
                }

                _transparentAssets.Clear();
                _widgetAssets.Clear();

                for (int i = 0; i < _visibleAssets.Count; i++)
                {
                    IAssetRenderAdapter a = _visibleAssets[i];
                    if (a.IsWidget)
                        _widgetAssets.Add(new TransparentAdapterEntry(a, a.GetCameraDepth(Camera.Position, Camera.Forward)));
                    else if (a.SpecialBlendMode(this))
                        _transparentAssets.Add(new TransparentAdapterEntry(a, a.GetCameraDepth(Camera.Position, Camera.Forward)));
                    else
                        a.Draw(this);
                }

                DrawJspSortPass(_jspNodes, secondPass: true);

                _transparentAssets.Sort(TransparentAdapterDepthComparer);
                for (int i = 0; i < _transparentAssets.Count; i++)
                    _transparentAssets[i].Adapter.Draw(this);

                _widgetAssets.Sort(TransparentAdapterDepthComparer);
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
            _visibleAssets.Clear();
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

    internal void DrawJspSortPass(IReadOnlyList<JspRenderNode> nodes, bool secondPass)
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
                bool matchesPass = secondPass
                    ? node.NodeInfos[node.AtomicIndex].sortOrder >= 2
                    : node.NodeInfos[node.AtomicIndex].sortOrder < 2;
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
                device.SetPixelShaderResource(1, null);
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
        if (disposed || (device == null && RecoveryAttemptOverride == null))
        {
            if (stopwatch != null && stopwatch.IsRunning)
                stopwatch.Reset();
            return null;
        }

        if (_recoveryState.State == DeviceRecoveryState.RecoveryFailed)
        {
            if (stopwatch != null && stopwatch.IsRunning)
                stopwatch.Reset();
            return null;
        }

        if (IsWindowPaused(control))
        {
            if (stopwatch != null && stopwatch.IsRunning)
                stopwatch.Reset();
            return RenderLoopPolicy.PausedPollIntervalMs;
        }

        long now = Stopwatch.GetTimestamp();

        if (_recoveryState.State == DeviceRecoveryState.Recovering)
        {
            double elapsedSinceAttemptMs = _lastRecoveryAttemptTimestamp == 0
                ? (_recoveryState.NextRetryDelayMs ?? 0)
                : Stopwatch.GetElapsedTime(_lastRecoveryAttemptTimestamp, now).TotalMilliseconds;

            if (!RenderLoopPolicy.ShouldAttemptRecovery(_recoveryState, isWindowPaused: false, elapsedSinceAttemptMs))
            {
                return RenderLoopPolicy.ComputeNextWakeupDelayMs(
                    _recoveryState,
                    isWindowPaused: false,
                    isOccluded: false,
                    elapsedSinceLastEventMs: elapsedSinceAttemptMs);
            }

            _lastRecoveryAttemptTimestamp = now;
            bool recovered = TryRecoverDevice();
            _recoveryState = RenderLoopPolicy.ApplyRecoveryAttemptResult(_recoveryState, recovered);
            RecoveryStateChanged?.Invoke(_recoveryState);

            if (recovered)
                return 0;

            if (stopwatch != null && stopwatch.IsRunning)
                stopwatch.Reset();
            return _recoveryState.NextRetryDelayMs;
        }

        if (IsOccluded)
        {
            double elapsedSinceProbeMs = _lastOcclusionProbeTimestamp == 0
                ? RenderLoopPolicy.OcclusionProbeIntervalMs
                : Stopwatch.GetElapsedTime(_lastOcclusionProbeTimestamp, now).TotalMilliseconds;

            if (!RenderLoopPolicy.ShouldProbeOcclusion(IsOccluded, IsDeviceLost, isWindowPaused: false, elapsedSinceProbeMs))
            {
                return RenderLoopPolicy.ComputeNextWakeupDelayMs(
                    isDeviceLost: false,
                    isWindowPaused: false,
                    isOccluded: true,
                    elapsedSinceLastProbeMs: elapsedSinceProbeMs);
            }

            _lastOcclusionProbeTimestamp = now;
            PresentOutcome probeOutcome = device.TestPresent();
            var probeTransition = RenderLoopPolicy.ApplyPresentOutcome(IsOccluded, probeOutcome);
            if (probeTransition.IsDeviceLost)
            {
                HandleDeviceLoss(probeTransition.DeviceLossKind);
                return _recoveryState.NextRetryDelayMs;
            }

            IsOccluded = probeTransition.IsOccluded;
            if (IsOccluded)
            {
                if (stopwatch.IsRunning)
                    stopwatch.Reset();
                return RenderLoopPolicy.OcclusionProbeIntervalMs;
            }
        }

        PresentOutcome presentOutcome;
        try
        {
            presentOutcome = MainLoop(control.ClientSize);
        }
        catch (SharpDXException ex)
        {
            DxgiDeviceLossKind loss = RenderLoopPolicy.ClassifyDeviceLoss(ex);
            if (loss != DxgiDeviceLossKind.None)
            {
                HandleDeviceLoss(loss);
                return _recoveryState.NextRetryDelayMs;
            }
            throw;
        }

        long afterPresent = Stopwatch.GetTimestamp();

        var transition = RenderLoopPolicy.ApplyPresentOutcome(IsOccluded, presentOutcome);
        if (transition.IsDeviceLost)
        {
            HandleDeviceLoss(transition.DeviceLossKind);
            return _recoveryState.NextRetryDelayMs;
        }

        if (transition.IsOccluded)
        {
            IsOccluded = true;
            _lastOcclusionProbeTimestamp = afterPresent;
            if (stopwatch.IsRunning)
                stopwatch.Reset();
            return RenderLoopPolicy.OcclusionProbeIntervalMs;
        }

        IsOccluded = false;
        return 0;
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
