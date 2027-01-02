using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Xunit;
using IndustrialPark.AssetEditors;
using IndustrialPark.Rendering;

namespace IndustrialParkTest.Rendering;

public sealed class SceneFramePassExecutorTests
{
    private sealed class StubAdapter : AssetRenderAdapterBase
    {
        public StubAdapter(
            uint assetId,
            bool isUi = false,
            float uiSortZ = 0f,
            bool isWidget = false,
            bool isSelected = false,
            bool shouldDraw = true,
            int? skyDomeOrder = null,
            ulong drawPasses = 0,
            bool specialBlend = false,
            float cameraDepth = 10f,
            float distance = 10f,
            Action onDraw = null,
            Action<int?> onDrawInPass = null)
        {
            AssetID = assetId;
            IsUI = isUi;
            UiSortZ = uiSortZ;
            IsWidget = isWidget;
            IsSelected = isSelected;
            _shouldDraw = shouldDraw;
            SkyDomeOrder = skyDomeOrder;
            _drawPasses = drawPasses;
            _specialBlend = specialBlend;
            _cameraDepth = cameraDepth;
            _distance = distance;
            OnDraw = onDraw;
            OnDrawInPass = onDrawInPass;
        }

        private readonly bool _shouldDraw;
        private readonly ulong _drawPasses;
        private readonly bool _specialBlend;
        private readonly float _cameraDepth;
        private readonly float _distance;

        public override uint AssetID { get; }
        public override object TargetAsset => null;
        public override bool IsUI { get; }
        public override float UiSortZ { get; }
        public override bool IsWidget { get; }
        public override bool IsSelected { get; }
        public override int? SkyDomeOrder { get; }
        public int MovementPreviewUpdates { get; private set; }
        public Action OnDraw { get; set; }
        public Action<int?> OnDrawInPass { get; set; }

        public override void CalculateTransformation(SharpRenderer renderer) { }
        public override bool ShouldDraw(SharpRenderer renderer) => _shouldDraw;
        public override void Draw(SharpRenderer renderer) => OnDraw?.Invoke();
        public override bool SpecialBlendMode(SharpRenderer renderer) => _specialBlend;
        internal override ulong GetDrawPasses(SharpRenderer renderer) => _drawPasses;
        public override float GetDistanceFrom(Vector3 position) => _distance;
        public override float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward) => _cameraDepth;
        public override void UpdateMovementPreview(double frames) => MovementPreviewUpdates++;
    }

    private sealed class ScenePassRecorder
    {
        public List<string> Events { get; } = new();
        public Matrix LastViewProjection { get; set; }
        public bool IsDrawingUI { get; set; }
        public bool MovementPreview { get; set; }
        public bool ShowSelectionOutline { get; set; } = true;
        public float CameraFarPlane { get; set; } = 1000f;
        public Vector3 CameraPosition { get; set; } = Vector3.Zero;
        public Vector3 CameraForward { get; set; } = Vector3.UnitZ;
        public ImmutableArray<IAssetRenderAdapter> RenderAdapters { get; set; } = ImmutableArray<IAssetRenderAdapter>.Empty;
        public ImmutableArray<JspRenderAdapter> JspAdapters { get; set; } = ImmutableArray<JspRenderAdapter>.Empty;
        public Dictionary<uint, (RenderWareModelFile Model, xJSPNodeInfo[] NodeInfos)> JspData { get; } = new();
        public Action<List<SharpRenderer.TransparentAdapterEntry>> OnDrawWidgets { get; set; }
        public Action<List<IAssetRenderAdapter>> OnDrawSelectionOutline { get; set; }
    }

    private readonly struct RecordingSceneCallbacks(ScenePassRecorder recorder) : ISceneFramePassCallbacks
    {
        public bool IsDrawingUI => recorder.IsDrawingUI;
        public bool MovementPreview => recorder.MovementPreview;
        public bool ShowSelectionOutline => recorder.ShowSelectionOutline;
        public float CameraFarPlane => recorder.CameraFarPlane;
        public Vector3 CameraPosition => recorder.CameraPosition;
        public Vector3 CameraForward => recorder.CameraForward;

        public void PrepareUiFrameState() => recorder.Events.Add("PrepareUiFrameState");

        public void SetViewProjection(Matrix viewProjection)
        {
            recorder.LastViewProjection = viewProjection;
            recorder.Events.Add("SetViewProjection");
        }

        public ImmutableArray<IAssetRenderAdapter> GetRenderAdaptersSnapshot() => recorder.RenderAdapters;
        public ImmutableArray<JspRenderAdapter> GetJspRenderAdaptersSnapshot() => recorder.JspAdapters;
        public bool ShouldDraw(IAssetRenderAdapter adapter) => adapter is StubAdapter stub ? stub.ShouldDraw(null) : true;

        public void DrawAdapter(IAssetRenderAdapter adapter)
        {
            recorder.Events.Add($"Draw:{adapter.AssetID}");
            if (adapter is StubAdapter stub)
                stub.OnDraw?.Invoke();
        }

        public void DrawAdapterInPass(IAssetRenderAdapter adapter, int? pass)
        {
            recorder.Events.Add($"DrawPass:{adapter.AssetID}:{(pass?.ToString() ?? "all")}");
            if (adapter is StubAdapter stub)
                stub.OnDrawInPass?.Invoke(pass);
        }

        public ulong GetDrawPasses(IAssetRenderAdapter adapter) => adapter is StubAdapter stub ? stub.GetDrawPasses(null) : 0;
        public bool SpecialBlendMode(IAssetRenderAdapter adapter) => adapter is StubAdapter stub && stub.SpecialBlendMode(null);
        public void StepFlySession() => recorder.Events.Add("StepFlySession");

        public void ComputeViewProjectionAndFrustum(float effectiveFarPlane, out BoundingFrustum frustum)
        {
            recorder.Events.Add($"ComputeFrustum:{effectiveFarPlane}");
            frustum = new BoundingFrustum(Matrix.OrthoLH(200f, 200f, -200f, 200f));
        }

        public void SetFillModeDefault() => recorder.Events.Add("SetFillModeDefault");
        public void SetWidgetAlpha(float alpha) => recorder.Events.Add($"SetWidgetAlpha:{alpha:0.0}");
        public void SetIgnoreDepth(bool ignoreDepth) => recorder.Events.Add($"SetIgnoreDepth:{ignoreDepth}");
        public void ApplyDepthState() => recorder.Events.Add("ApplyDepthState");

        public RenderWareModelFile ResolveJspModel(JspRenderAdapter adapter) =>
            recorder.JspData.TryGetValue(adapter.AssetID, out var data) ? data.Model : null;

        public xJSPNodeInfo[] ResolveJspNodeInfos(JspRenderAdapter adapter) =>
            recorder.JspData.TryGetValue(adapter.AssetID, out var data) ? data.NodeInfos : null;

        public void IncrementDebugObjectsDrawn() => recorder.Events.Add("IncrementDebugObjectsDrawn");

        public bool ShouldDrawAtomic(
            ref BoundingFrustum frustum,
            IReadOnlyList<RenderWareModelFile.AtomicBounds> atomicBounds,
            int atomicIndex,
            bool isSelected) => true;

        public RenderWareModelFile.JspPassState BeginJspPass()
        {
            recorder.Events.Add("BeginJspPass");
            return default;
        }

        public void DrawJspNodeInPass(
            JspRenderAdapter adapter,
            RenderWareModelFile model,
            int atomicIndex,
            xJSPNodeInfo[] nodeInfos,
            ref RenderWareModelFile.JspPassState passState)
        {
            recorder.Events.Add($"DrawJspNode:{adapter.AssetID}:{atomicIndex}:sort={nodeInfos[atomicIndex].sortOrder}");
        }

        public void EndJspPass() => recorder.Events.Add("EndJspPass");

        public void DrawWidgetAssets(List<SharpRenderer.TransparentAdapterEntry> widgetAssets)
        {
            for (int i = 0; i < widgetAssets.Count; i++)
                recorder.Events.Add($"Widget:{widgetAssets[i].Adapter.AssetID}");
            recorder.OnDrawWidgets?.Invoke(widgetAssets);
        }

        public void DrawSelectionOutline(List<IAssetRenderAdapter> assets)
        {
            for (int i = 0; i < assets.Count; i++)
                recorder.Events.Add($"Outline:{assets[i].AssetID}");
            recorder.OnDrawSelectionOutline?.Invoke(assets);
        }
    }

    private sealed class WidgetPassRecorder
    {
        public List<string> Events { get; } = new();
        public bool WireframeWidgets { get; set; }
        public Action<IAssetRenderAdapter> OnDraw { get; set; }
    }

    private readonly struct RecordingWidgetCallbacks(WidgetPassRecorder recorder, WidgetMeshRenderer widgetRenderer) : WidgetMeshRenderer.IWidgetPassCallbacks
    {
        public bool WireframeWidgets => recorder.WireframeWidgets;
        public void SetWidgetAlpha(float alpha) => recorder.Events.Add($"Alpha:{alpha:0.0}");
        public void SetFillModeSolid() => recorder.Events.Add("FillSolid");
        public void SetFillModeWireframe() => recorder.Events.Add("FillWireframe");
        public void SetFillModeDefault() => recorder.Events.Add("FillDefault");
        public void SetDefaultDepthState() => recorder.Events.Add("DefaultDepth");
        public void BeginWidgetPass() => recorder.Events.Add($"BeginPass:wf={widgetRenderer.DrawingWidgetWireframe}");
        public void EndWidgetPass() => recorder.Events.Add($"EndPass:wf={widgetRenderer.DrawingWidgetWireframe}");

        public void DrawWidget(IAssetRenderAdapter adapter)
        {
            recorder.Events.Add($"Draw:{adapter.AssetID}:wf={widgetRenderer.DrawingWidgetWireframe}");
            recorder.OnDraw?.Invoke(adapter);
        }
    }

    private sealed class TestAssetJSP : AssetJSP
    {
        public TestAssetJSP() : base("TEST_JSP", AssetType.JSP, Array.Empty<byte>()) { }
        public void SetInvisibleAtomics(bool[] flags) => _dontDrawMeshNumber = flags;
    }

    private static (JspRenderAdapter Adapter, RenderWareModelFile Model, xJSPNodeInfo[] NodeInfos) CreateJspFixture(
        uint assetId,
        bool isSelected,
        xJSPNodeInfo[] nodeInfos,
        bool[] invisibleAtomics = null)
    {
        var jsp = (TestAssetJSP)RuntimeHelpers.GetUninitializedObject(typeof(TestAssetJSP));
        jsp.assetID = assetId;
        jsp.assetType = AssetType.JSP;
        jsp.isSelected = isSelected;
        jsp.SetInvisibleAtomics(invisibleAtomics ?? Array.Empty<bool>());

        var model = new RenderWareModelFile(null, Array.Empty<RenderWareFile.RWSection>());
        for (int i = 0; i < nodeInfos.Length; i++)
            model.AddToMeshList((SharpMesh)RuntimeHelpers.GetUninitializedObject(typeof(SharpMesh)));

        var adapter = new JspRenderAdapter(jsp, new GpuResourceRegistry());
        return (adapter, model, nodeInfos);
    }

    [Fact]
    public void ExecuteFrame_3DScenePass_ExecutesPassesInExactOrderAndRestoresDepth()
    {
        var executor = new SceneFramePassExecutor();
        var recorder = new ScenePassRecorder { MovementPreview = true, ShowSelectionOutline = true };

        var sky2 = new StubAdapter(102, skyDomeOrder: 2);
        var sky1 = new StubAdapter(101, skyDomeOrder: 1);
        var opaque = new StubAdapter(201, isSelected: true);
        var split = new StubAdapter(202, drawPasses: (1UL << DrawPasses.Opaque) | (1UL << 25), cameraDepth: 15f);
        var transparentFar = new StubAdapter(301, specialBlend: true, cameraDepth: 50f);
        var transparentNear = new StubAdapter(302, specialBlend: true, cameraDepth: 5f);
        var widgetNear = new StubAdapter(401, isWidget: true, distance: 5f);
        var widgetFar = new StubAdapter(402, isWidget: true, isSelected: true, distance: 30f);
        var hidden = new StubAdapter(501, shouldDraw: false);

        var (jspAdapter, jspModel, jspNodes) = CreateJspFixture(
            assetId: 600,
            isSelected: true,
            nodeInfos:
            [
                new xJSPNodeInfo { sortOrder = 0 },
                new xJSPNodeInfo { sortOrder = 2 },
                new xJSPNodeInfo { sortOrder = 1 },
            ],
            invisibleAtomics: [false, false, true]);

        recorder.RenderAdapters = [sky2, sky1, opaque, split, transparentNear, transparentFar, widgetNear, widgetFar, hidden];
        recorder.JspAdapters = [jspAdapter];
        recorder.JspData[600] = (jspModel, jspNodes);

        var callbacks = new RecordingSceneCallbacks(recorder);
        executor.ExecuteFrame(in callbacks, effectiveFarPlane: 500f, movementPreviewFrames: 1.0);

        Assert.Equal(0, executor.TotalScratchCount);
        Assert.Equal(1, hidden.MovementPreviewUpdates);
        Assert.Equal(1, opaque.MovementPreviewUpdates);

        Assert.Equal(
            [
                "StepFlySession",
                "ComputeFrustum:500",
                "SetFillModeDefault",
                "SetWidgetAlpha:0.5",
                "SetIgnoreDepth:True",
                "Draw:101",
                "Draw:102",
                "SetIgnoreDepth:False",
                "ApplyDepthState",
                "IncrementDebugObjectsDrawn",
                "BeginJspPass",
                "DrawJspNode:600:0:sort=0",
                "EndJspPass",
                "Draw:201",
                "DrawPass:202:0",
                "BeginJspPass",
                "DrawJspNode:600:1:sort=2",
                "EndJspPass",
                "DrawPass:202:25",
                "DrawPass:301:all",
                "DrawPass:302:all",
                "BeginJspPass",
                "DrawJspNode:600:2:sort=1",
                "EndJspPass",
                "Widget:402",
                "Widget:401",
                "Outline:600",
                "Outline:201",
                "Outline:402",
            ],
            recorder.Events);
    }

    [Fact]
    public void ExecuteFrame_UiOrthoPass_SetsOrthoProjectionAndSortsByZDescendingThenSequence()
    {
        var executor = new SceneFramePassExecutor();
        var recorder = new ScenePassRecorder { IsDrawingUI = true, CameraFarPlane = 250f };

        var uiMidFirst = new StubAdapter(1, isUi: true, uiSortZ: 5f);
        var uiBack = new StubAdapter(2, isUi: true, uiSortZ: 20f);
        var uiMidSecond = new StubAdapter(3, isUi: true, uiSortZ: 5f);
        var uiFront = new StubAdapter(4, isUi: true, uiSortZ: -1f);
        var uiHidden = new StubAdapter(5, isUi: true, uiSortZ: 100f, shouldDraw: false);
        var nonUi = new StubAdapter(6, isUi: false, uiSortZ: 100f);

        recorder.RenderAdapters = [uiMidFirst, uiBack, uiMidSecond, uiFront, uiHidden, nonUi];

        var callbacks = new RecordingSceneCallbacks(recorder);
        executor.ExecuteFrame(in callbacks, effectiveFarPlane: 250f, movementPreviewFrames: 1.0);

        Assert.Equal(0, executor.TotalScratchCount);
        Assert.Equal(Matrix.OrthoOffCenterRH(0, 640, -480, 0, -250f, 250f), recorder.LastViewProjection);
        Assert.Equal(
            [
                "PrepareUiFrameState",
                "SetViewProjection",
                "Draw:2",
                "Draw:1",
                "Draw:3",
                "Draw:4",
            ],
            recorder.Events);
    }

    [Theory]
    [InlineData("ui")]
    [InlineData("skydome")]
    [InlineData("opaque")]
    [InlineData("transparent")]
    [InlineData("widget")]
    [InlineData("outline")]
    public void ExecuteFrame_WhenPassThrows_ClearsAllScratchListsAndRestoresSkyDomeDepth(string failStage)
    {
        var executor = new SceneFramePassExecutor();
        var recorder = new ScenePassRecorder
        {
            IsDrawingUI = failStage == "ui",
            ShowSelectionOutline = true,
        };

        var ui = new StubAdapter(1, isUi: true, onDraw: failStage == "ui" ? () => throw new InvalidOperationException("ui boom") : null);
        var sky = new StubAdapter(2, skyDomeOrder: 0, onDraw: failStage == "skydome" ? () => throw new InvalidOperationException("sky boom") : null);
        var opaque = new StubAdapter(3, isSelected: true, onDraw: failStage == "opaque" ? () => throw new InvalidOperationException("opaque boom") : null);
        var transparent = new StubAdapter(4, specialBlend: true, onDrawInPass: failStage == "transparent" ? _ => throw new InvalidOperationException("transparent boom") : null);
        var widget = new StubAdapter(5, isWidget: true);

        recorder.RenderAdapters = [ui, sky, opaque, transparent, widget];
        if (failStage == "widget")
            recorder.OnDrawWidgets = _ => throw new InvalidOperationException("widget boom");
        if (failStage == "outline")
            recorder.OnDrawSelectionOutline = _ => throw new InvalidOperationException("outline boom");

        var callbacks = new RecordingSceneCallbacks(recorder);
        Assert.Throws<InvalidOperationException>((Action)(() =>
            executor.ExecuteFrame(in callbacks, effectiveFarPlane: 500f, movementPreviewFrames: 1.0)));

        Assert.Equal(0, executor.TotalScratchCount);
        if (failStage == "skydome")
        {
            Assert.Contains("SetIgnoreDepth:False", recorder.Events);
            Assert.Contains("ApplyDepthState", recorder.Events);
        }
    }

    [Fact]
    public void DrawOpaqueParts_SplitsBitmaskPassesAndHandlesUnsplitAdapters()
    {
        var executor = new SceneFramePassExecutor();
        var recorder = new ScenePassRecorder();
        var callbacks = new RecordingSceneCallbacks(recorder);
        var blended = new List<SharpRenderer.TransparentAdapterEntry>();

        // Multi-pass bitmask: opaque drawn immediately, blended passes queued in ascending bit order.
        var split = new StubAdapter(10, drawPasses: (1UL << DrawPasses.Opaque) | (1UL << 12) | (1UL << 40), cameraDepth: 7f);
        executor.DrawOpaqueParts(in callbacks, split, blended);
        Assert.Equal(["DrawPass:10:0"], recorder.Events);
        Assert.Equal([new(split, 7f, 12), new(split, 7f, 40)], blended);

        // Blended-only bitmask: no immediate draw, both passes queued.
        recorder.Events.Clear();
        blended.Clear();
        var blendedOnly = new StubAdapter(11, drawPasses: (1UL << 15) | (1UL << 31), cameraDepth: 3f);
        executor.DrawOpaqueParts(in callbacks, blendedOnly, blended);
        Assert.Empty(recorder.Events);
        Assert.Equal([new(blendedOnly, 3f, 15), new(blendedOnly, 3f, 31)], blended);

        // Opaque-only bitmask: drawn whole immediately, nothing queued.
        recorder.Events.Clear();
        blended.Clear();
        var opaqueOnly = new StubAdapter(12, drawPasses: 1UL << DrawPasses.Opaque, specialBlend: true);
        executor.DrawOpaqueParts(in callbacks, opaqueOnly, blended);
        Assert.Equal(["Draw:12"], recorder.Events);
        Assert.Empty(blended);

        // Zero bitmask with SpecialBlendMode == true: queued whole (Pass == null).
        recorder.Events.Clear();
        blended.Clear();
        var unsplitBlended = new StubAdapter(13, drawPasses: 0, specialBlend: true, cameraDepth: 9f);
        executor.DrawOpaqueParts(in callbacks, unsplitBlended, blended);
        Assert.Empty(recorder.Events);
        Assert.Equal([new(unsplitBlended, 9f, null)], blended);
    }

    [Fact]
    public void WidgetMeshRenderer_DrawWidgetAssets_WireframeDualPassAndStateRestoration()
    {
        var widgetRenderer = new WidgetMeshRenderer();
        var recorder = new WidgetPassRecorder { WireframeWidgets = true };
        var callbacks = new RecordingWidgetCallbacks(recorder, widgetRenderer);

        var widgets = new List<SharpRenderer.TransparentAdapterEntry>
        {
            new(new StubAdapter(1, isWidget: true, isSelected: true), 20f),
            new(new StubAdapter(2, isWidget: true, isSelected: false), 10f),
        };

        widgetRenderer.DrawWidgetAssets(in callbacks, widgets);

        Assert.False(widgetRenderer.DrawingWidgetWireframe);
        Assert.Equal(
            [
                "Alpha:0.4",
                "FillSolid",
                "BeginPass:wf=False",
                "Draw:1:wf=False",
                "EndPass:wf=False",
                "FillDefault",
                "DefaultDepth",
                "Alpha:0.9",
                "FillWireframe",
                "BeginPass:wf=True",
                "Draw:1:wf=True",
                "Draw:2:wf=True",
                "EndPass:wf=True",
                "FillDefault",
                "DefaultDepth",
            ],
            recorder.Events);
    }

    [Fact]
    public void WidgetMeshRenderer_DrawWidgetAssets_WhenWireframeThrows_RestoresWireframeFlagAndStates()
    {
        var widgetRenderer = new WidgetMeshRenderer();
        var recorder = new WidgetPassRecorder
        {
            WireframeWidgets = true,
            OnDraw = _ => throw new InvalidOperationException("widget wireframe boom"),
        };
        var callbacks = new RecordingWidgetCallbacks(recorder, widgetRenderer);

        var widgets = new List<SharpRenderer.TransparentAdapterEntry>
        {
            new(new StubAdapter(1, isWidget: true, isSelected: false), 10f),
        };

        Assert.Throws<InvalidOperationException>((Action)(() =>
            widgetRenderer.DrawWidgetAssets(in callbacks, widgets)));

        Assert.False(widgetRenderer.DrawingWidgetWireframe);
        Assert.Equal(
            [
                "Alpha:0.9",
                "FillWireframe",
                "BeginPass:wf=True",
                "Draw:1:wf=True",
                "EndPass:wf=True",
                "FillDefault",
                "DefaultDepth",
            ],
            recorder.Events);
    }

    [Fact]
    public void StepFlySession_TerminatesStaleEditorAndDispatchesAliveEditor()
    {
        using var renderer = new SharpRenderer();
        var stubEditor = (InternalFlyEditor)RuntimeHelpers.GetUninitializedObject(typeof(InternalFlyEditor));

        // Null editor while Playing terminates cleanly via production StepFlySession().
        renderer.SetFlySessionStateForTest(SharpRenderer.FlySessionMode.Playing, null);
        renderer.StepFlySession();
        Assert.Equal(SharpRenderer.FlySessionMode.None, renderer.ActiveFlySessionMode);
        Assert.Null(renderer.ActiveFlyEditor);

        // Stale (dead) non-null editor terminates without invoking Record or Play.
        int recordCalls = 0;
        int playCalls = 0;
        renderer.SetFlySessionStateForTest(SharpRenderer.FlySessionMode.Recording, stubEditor);
        renderer.StepFlySession(_ => false, _ => recordCalls++, _ => playCalls++);
        Assert.Equal(SharpRenderer.FlySessionMode.None, renderer.ActiveFlySessionMode);
        Assert.Null(renderer.ActiveFlyEditor);
        Assert.Equal(0, recordCalls);
        Assert.Equal(0, playCalls);

        // Alive editor dispatches Play and Record respectively.
        renderer.SetFlySessionStateForTest(SharpRenderer.FlySessionMode.Playing, stubEditor);
        renderer.StepFlySession(_ => true, _ => recordCalls++, _ => playCalls++);
        Assert.Equal(1, playCalls);
        Assert.Equal(0, recordCalls);

        renderer.SetFlySessionStateForTest(SharpRenderer.FlySessionMode.Recording, stubEditor);
        renderer.StepFlySession(_ => true, _ => recordCalls++, _ => playCalls++);
        Assert.Equal(1, playCalls);
        Assert.Equal(1, recordCalls);
    }
}
