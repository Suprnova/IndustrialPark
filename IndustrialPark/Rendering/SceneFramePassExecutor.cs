using IndustrialPark.Assets;
using SharpDX;
using System.Collections.Generic;
using System.Collections.Immutable;

namespace IndustrialPark.Rendering;

internal interface ISceneFramePassCallbacks
{
    bool IsDrawingUI { get; }
    bool MovementPreview { get; }
    bool ShowSelectionOutline { get; }
    float CameraFarPlane { get; }
    Vector3 CameraPosition { get; }
    Vector3 CameraForward { get; }

    void PrepareUiFrameState();
    void SetViewProjection(Matrix viewProjection);
    ImmutableArray<IAssetRenderAdapter> GetRenderAdaptersSnapshot();
    ImmutableArray<JspRenderAdapter> GetJspRenderAdaptersSnapshot();
    bool ShouldDraw(IAssetRenderAdapter adapter);
    void DrawAdapter(IAssetRenderAdapter adapter);
    void DrawAdapterInPass(IAssetRenderAdapter adapter, int? pass);
    ulong GetDrawPasses(IAssetRenderAdapter adapter);
    bool SpecialBlendMode(IAssetRenderAdapter adapter);
    void StepFlySession();
    void ComputeViewProjectionAndFrustum(float effectiveFarPlane, out BoundingFrustum frustum);
    void SetFillModeDefault();
    void SetWidgetAlpha(float alpha);
    void SetIgnoreDepth(bool ignoreDepth);
    void ApplyDepthState();
    RenderWareModelFile ResolveJspModel(JspRenderAdapter adapter);
    xJSPNodeInfo[] ResolveJspNodeInfos(JspRenderAdapter adapter);
    void IncrementDebugObjectsDrawn();
    bool ShouldDrawAtomic(
        ref BoundingFrustum frustum,
        IReadOnlyList<RenderWareModelFile.AtomicBounds> atomicBounds,
        int atomicIndex,
        bool isSelected);
    RenderWareModelFile.JspPassState BeginJspPass();
    void DrawJspNodeInPass(
        JspRenderAdapter adapter,
        RenderWareModelFile model,
        int atomicIndex,
        xJSPNodeInfo[] nodeInfos,
        ref RenderWareModelFile.JspPassState passState);
    void EndJspPass();
    void DrawWidgetAssets(List<SharpRenderer.TransparentAdapterEntry> widgetAssets);
    void DrawSelectionOutline(List<IAssetRenderAdapter> assets);
}

/// <summary>
/// Owns reusable per-frame scratch collections and orchestrates UI ortho and 3D scene render passes.
/// </summary>
internal sealed class SceneFramePassExecutor
{
    private readonly List<SharpRenderer.JspRenderNode> _jspNodes = new();
    private readonly List<SharpRenderer.JspRenderNode> _invisibleJspNodes = new();
    private readonly List<IAssetRenderAdapter> _visibleAssets = new();
    private readonly List<IAssetRenderAdapter> _skyDomes = new();
    private readonly List<SharpRenderer.TransparentAdapterEntry> _transparentAssets = new();
    private readonly List<SharpRenderer.TransparentAdapterEntry> _widgetAssets = new();
    private readonly List<UiRenderEntry> _uiAssets = new();
    private readonly List<IAssetRenderAdapter> _selectedOutlineAssets = new();

    internal int TotalScratchCount =>
        _jspNodes.Count +
        _invisibleJspNodes.Count +
        _visibleAssets.Count +
        _skyDomes.Count +
        _transparentAssets.Count +
        _widgetAssets.Count +
        _uiAssets.Count +
        _selectedOutlineAssets.Count;

    internal void PrepareUiFrameState(SharpDevice device)
    {
        device.SetFillModeDefault();
        device.SetCullModeNone();
        device.ApplyRasterState();
        device.SetDefaultDepthState();
        device.SetBlendStateAlphaBlend();
        device.SetDefaultSamplerState();
        device.UpdateAllStates();
    }

    internal void ExecuteFrame(SharpRenderer renderer, float effectiveFarPlane, double movementPreviewFrames)
    {
        var callbacks = new RendererSceneFramePassCallbacks(renderer, this);
        ExecuteFrame(in callbacks, effectiveFarPlane, movementPreviewFrames);
    }

    internal void ExecuteFrame<TCallbacks>(
        in TCallbacks callbacks,
        float effectiveFarPlane,
        double movementPreviewFrames)
        where TCallbacks : struct, ISceneFramePassCallbacks
    {
        try
        {
            if (callbacks.IsDrawingUI)
                ExecuteUiPass(in callbacks);
            else
                Execute3DScenePass(in callbacks, effectiveFarPlane, movementPreviewFrames);
        }
        finally
        {
            ClearScratchLists();
        }
    }

    private void ExecuteUiPass<TCallbacks>(in TCallbacks callbacks)
        where TCallbacks : struct, ISceneFramePassCallbacks
    {
        callbacks.PrepareUiFrameState();
        float farPlane = callbacks.CameraFarPlane;
        callbacks.SetViewProjection(Matrix.OrthoOffCenterRH(0, 640, -480, 0, -farPlane, farPlane));

        _uiAssets.Clear();
        ImmutableArray<IAssetRenderAdapter> adapters = callbacks.GetRenderAdaptersSnapshot();
        for (int i = 0; i < adapters.Length; i++)
        {
            IAssetRenderAdapter a = adapters[i];
            if (a.IsUI && callbacks.ShouldDraw(a))
                _uiAssets.Add(new UiRenderEntry(a, a.UiSortZ, _uiAssets.Count));
        }

        RenderPassSorting.SortUiEntries(_uiAssets);
        for (int i = 0; i < _uiAssets.Count; i++)
            callbacks.DrawAdapter(_uiAssets[i].Adapter);
    }

    private void Execute3DScenePass<TCallbacks>(
        in TCallbacks callbacks,
        float effectiveFarPlane,
        double movementPreviewFrames)
        where TCallbacks : struct, ISceneFramePassCallbacks
    {
        callbacks.StepFlySession();
        callbacks.ComputeViewProjectionAndFrustum(effectiveFarPlane, out BoundingFrustum frustum);

        callbacks.SetFillModeDefault();
        callbacks.SetWidgetAlpha(0.5f);

        _visibleAssets.Clear();
        _skyDomes.Clear();
        ImmutableArray<IAssetRenderAdapter> adapters = callbacks.GetRenderAdaptersSnapshot();
        for (int i = 0; i < adapters.Length; i++)
        {
            IAssetRenderAdapter a = adapters[i];
            if (callbacks.ShouldDraw(a))
            {
                _visibleAssets.Add(a);
                if (a.SkyDomeOrder != null)
                    RenderPassSorting.InsertSkyDome(_skyDomes, a);
            }
            if (callbacks.MovementPreview)
                a.UpdateMovementPreview(movementPreviewFrames);
        }

        DrawSkyDomes(in callbacks, _skyDomes);

        _jspNodes.Clear();
        _invisibleJspNodes.Clear();
        ImmutableArray<JspRenderAdapter> jspAdaptersSnapshot = callbacks.GetJspRenderAdaptersSnapshot();
        for (int j = 0; j < jspAdaptersSnapshot.Length; j++)
        {
            JspRenderAdapter jspAdapter = jspAdaptersSnapshot[j];
            AssetJSP a = jspAdapter.JspAsset;
            if (!callbacks.ShouldDraw(jspAdapter))
                continue;

            RenderWareModelFile model = callbacks.ResolveJspModel(jspAdapter);
            xJSPNodeInfo[] nodeInfos = callbacks.ResolveJspNodeInfos(jspAdapter);
            if (a.assetType == AssetType.JSP &&
                model != null && nodeInfos != null && nodeInfos.Length == model.meshList.Count)
            {
                callbacks.IncrementDebugObjectsDrawn();
                for (int i = model.meshList.Count - 1; i >= 0; i--)
                {
                    if (model.meshList[i] == null)
                        continue;
                    if (!callbacks.ShouldDrawAtomic(ref frustum, model.atomicBounds, i, a.isSelected))
                        continue;
                    List<SharpRenderer.JspRenderNode> nodes = RenderWareModelFile.IsInvisibleAtomic(a.DontDrawMeshNumber, i)
                        ? _invisibleJspNodes
                        : _jspNodes;
                    nodes.Add(new SharpRenderer.JspRenderNode(a, i, nodeInfos, nodes.Count, jspAdapter, model));
                }
            }
            else
            {
                callbacks.DrawAdapter(jspAdapter);
            }
        }

        RenderPassSorting.SortJspNodes(_jspNodes);
        DrawJspSortPass(in callbacks, _jspNodes, secondPass: false);

        _transparentAssets.Clear();
        _widgetAssets.Clear();

        Vector3 cameraPosition = callbacks.CameraPosition;
        for (int i = 0; i < _visibleAssets.Count; i++)
        {
            IAssetRenderAdapter a = _visibleAssets[i];
            if (a.SkyDomeOrder != null)
                continue;
            if (a.IsWidget)
                _widgetAssets.Add(new SharpRenderer.TransparentAdapterEntry(a, RenderPassSorting.GetWidgetDistance(a, cameraPosition)));
            else
                DrawOpaqueParts(in callbacks, a, _transparentAssets);
        }

        DrawJspSortPass(in callbacks, _jspNodes, secondPass: true);

        RenderPassSorting.SortTransparentAdapterEntries(_transparentAssets);
        for (int i = 0; i < _transparentAssets.Count; i++)
            callbacks.DrawAdapterInPass(_transparentAssets[i].Adapter, _transparentAssets[i].Pass);

        DrawJspSortPass(in callbacks, _invisibleJspNodes, secondPass: null);

        RenderPassSorting.SortTransparentAdapterEntries(_widgetAssets);
        callbacks.DrawWidgetAssets(_widgetAssets);

        if (callbacks.ShowSelectionOutline)
        {
            _selectedOutlineAssets.Clear();
            for (int i = 0; i < jspAdaptersSnapshot.Length; i++)
                if (jspAdaptersSnapshot[i].IsSelected)
                    _selectedOutlineAssets.Add(jspAdaptersSnapshot[i]);
            for (int i = 0; i < _visibleAssets.Count; i++)
                if (_visibleAssets[i].IsSelected)
                    _selectedOutlineAssets.Add(_visibleAssets[i]);
            if (_selectedOutlineAssets.Count > 0)
                callbacks.DrawSelectionOutline(_selectedOutlineAssets);
        }
    }

    /// <summary>Draws the opaque parts of an asset and adds the others to <paramref name="blendedParts"/>.</summary>
    internal void DrawOpaqueParts(
        SharpRenderer renderer,
        IAssetRenderAdapter adapter,
        List<SharpRenderer.TransparentAdapterEntry> blendedParts)
    {
        var callbacks = new RendererSceneFramePassCallbacks(renderer, this);
        DrawOpaqueParts(in callbacks, adapter, blendedParts);
    }

    internal void DrawOpaqueParts<TCallbacks>(
        in TCallbacks callbacks,
        IAssetRenderAdapter adapter,
        List<SharpRenderer.TransparentAdapterEntry> blendedParts)
        where TCallbacks : struct, ISceneFramePassCallbacks
    {
        const ulong opaque = 1UL << DrawPasses.Opaque;
        ulong passes = callbacks.GetDrawPasses(adapter);
        if (passes == opaque || (passes == 0 && !callbacks.SpecialBlendMode(adapter)))
        {
            callbacks.DrawAdapter(adapter);
            return;
        }

        float depth = adapter.GetCameraDepth(callbacks.CameraPosition, callbacks.CameraForward);
        if (passes == 0)
        {
            blendedParts.Add(new SharpRenderer.TransparentAdapterEntry(adapter, depth));
            return;
        }

        if ((passes & opaque) != 0)
            callbacks.DrawAdapterInPass(adapter, DrawPasses.Opaque);
        for (ulong blended = passes & ~opaque; blended != 0; blended &= blended - 1)
            blendedParts.Add(new SharpRenderer.TransparentAdapterEntry(adapter, depth, System.Numerics.BitOperations.TrailingZeroCount(blended)));
    }

    internal void DrawSkyDomes(SharpRenderer renderer, List<IAssetRenderAdapter> skyDomes)
    {
        var callbacks = new RendererSceneFramePassCallbacks(renderer, this);
        DrawSkyDomes(in callbacks, skyDomes);
    }

    internal void DrawSkyDomes<TCallbacks>(in TCallbacks callbacks, List<IAssetRenderAdapter> skyDomes)
        where TCallbacks : struct, ISceneFramePassCallbacks
    {
        if (skyDomes.Count == 0)
            return;

        callbacks.SetIgnoreDepth(true);
        try
        {
            for (int i = 0; i < skyDomes.Count; i++)
                callbacks.DrawAdapter(skyDomes[i]);
        }
        finally
        {
            callbacks.SetIgnoreDepth(false);
            callbacks.ApplyDepthState();
        }
    }

    /// <param name="secondPass">Which of the two sort passes to draw, or <see langword="null"/> to draw all nodes.</param>
    internal void DrawJspSortPass(
        SharpRenderer renderer,
        IReadOnlyList<SharpRenderer.JspRenderNode> nodes,
        bool? secondPass)
    {
        var callbacks = new RendererSceneFramePassCallbacks(renderer, this);
        DrawJspSortPass(in callbacks, nodes, secondPass);
    }

    internal void DrawJspSortPass<TCallbacks>(
        in TCallbacks callbacks,
        IReadOnlyList<SharpRenderer.JspRenderNode> nodes,
        bool? secondPass)
        where TCallbacks : struct, ISceneFramePassCallbacks
    {
        if (nodes == null || nodes.Count == 0)
            return;

        bool passStarted = false;
        RenderWareModelFile.JspPassState passState = default;

        try
        {
            for (int i = 0; i < nodes.Count; i++)
            {
                SharpRenderer.JspRenderNode node = nodes[i];
                bool matchesPass = secondPass is not bool second ||
                    node.NodeInfos[node.AtomicIndex].sortOrder >= 2 == second;
                if (!matchesPass || node.Adapter == null || node.Model == null)
                    continue;

                if (!passStarted)
                {
                    passState = callbacks.BeginJspPass();
                    passStarted = true;
                }

                callbacks.DrawJspNodeInPass(node.Adapter, node.Model, node.AtomicIndex, node.NodeInfos, ref passState);
            }
        }
        finally
        {
            if (passStarted)
                callbacks.EndJspPass();
        }
    }

    private void ClearScratchLists()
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

    private readonly struct RendererSceneFramePassCallbacks : ISceneFramePassCallbacks
    {
        private readonly SharpRenderer _renderer;
        private readonly SceneFramePassExecutor _executor;

        public RendererSceneFramePassCallbacks(SharpRenderer renderer, SceneFramePassExecutor executor)
        {
            _renderer = renderer;
            _executor = executor;
        }

        public bool IsDrawingUI => _renderer.isDrawingUI;
        public bool MovementPreview => EntityRenderAdapterHelpers.MovementPreview;
        public bool ShowSelectionOutline => _renderer.showSelectionOutline;
        public float CameraFarPlane => _renderer.Camera.FarPlane;
        public Vector3 CameraPosition => _renderer.Camera.Position;
        public Vector3 CameraForward => _renderer.Camera.Forward;

        public void PrepareUiFrameState() => _executor.PrepareUiFrameState(_renderer.device);
        public void SetViewProjection(Matrix viewProjection) => _renderer.viewProjection = viewProjection;
        public ImmutableArray<IAssetRenderAdapter> GetRenderAdaptersSnapshot() => _renderer.Assets.GetRenderAdaptersSnapshot();
        public ImmutableArray<JspRenderAdapter> GetJspRenderAdaptersSnapshot() => _renderer.Assets.GetJspRenderAdaptersSnapshot();
        public bool ShouldDraw(IAssetRenderAdapter adapter) => adapter.ShouldDraw(_renderer);
        public void DrawAdapter(IAssetRenderAdapter adapter) => adapter.Draw(_renderer);
        public void DrawAdapterInPass(IAssetRenderAdapter adapter, int? pass) => _renderer.DrawInPass(adapter, pass);
        public ulong GetDrawPasses(IAssetRenderAdapter adapter) => adapter.GetDrawPasses(_renderer);
        public bool SpecialBlendMode(IAssetRenderAdapter adapter) => adapter.SpecialBlendMode(_renderer);
        public void StepFlySession() => _renderer.StepFlySession();

        public void ComputeViewProjectionAndFrustum(float effectiveFarPlane, out BoundingFrustum frustum)
        {
            _renderer.Camera.GetViewProjectionAndFrustum(effectiveFarPlane, out _renderer.viewProjection, out _renderer.frustum);
            frustum = _renderer.frustum;
        }

        public void SetFillModeDefault() => _renderer.device.SetFillModeDefault();
        public void SetWidgetAlpha(float alpha) => _renderer.WidgetAlpha = alpha;
        public void SetIgnoreDepth(bool ignoreDepth) => _renderer.device.IgnoreDepth = ignoreDepth;
        public void ApplyDepthState() => _renderer.device.ApplyDepthState();
        public RenderWareModelFile ResolveJspModel(JspRenderAdapter adapter) => adapter.ResolveModel(_renderer.GpuResources);
        public xJSPNodeInfo[] ResolveJspNodeInfos(JspRenderAdapter adapter) => adapter.ResolveNodeInfos(_renderer.Assets);

        public void IncrementDebugObjectsDrawn()
        {
#if DEBUG
            SharpRenderer.TotalObjectsDrawn++;
#endif
        }

        public bool ShouldDrawAtomic(
            ref BoundingFrustum frustum,
            IReadOnlyList<RenderWareModelFile.AtomicBounds> atomicBounds,
            int atomicIndex,
            bool isSelected) =>
            SharpRenderer.ShouldDrawAtomic(ref frustum, atomicBounds, atomicIndex, isSelected);

        public RenderWareModelFile.JspPassState BeginJspPass() =>
            RenderWareModelFile.BeginJspPass(_renderer, Matrix.Identity);

        public void DrawJspNodeInPass(
            JspRenderAdapter adapter,
            RenderWareModelFile model,
            int atomicIndex,
            xJSPNodeInfo[] nodeInfos,
            ref RenderWareModelFile.JspPassState passState) =>
            adapter.DrawNodeInPass(_renderer, model, atomicIndex, nodeInfos, ref passState);

        public void EndJspPass() => RenderWareModelFile.EndJspPass(_renderer);
        public void DrawWidgetAssets(List<SharpRenderer.TransparentAdapterEntry> widgetAssets) => _renderer.DrawWidgetAssets(widgetAssets);
        public void DrawSelectionOutline(List<IAssetRenderAdapter> assets) => _renderer._selectionOutlinePass.Draw(_renderer, assets);
    }
}
