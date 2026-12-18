using EvilHop.Assets;
using EvilHop.Common;
using EvilHop.Primitives;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.RenderData;
using RenderWareFile;
using SharpDX;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Xunit;
using Asset = IndustrialPark.Assets.Asset;
using Vector3 = SharpDX.Vector3;

namespace IndustrialParkTest;

public class ViewportPickingDispatcherTests
{
    private sealed class HeadlessRenderContext : IRenderContext
    {
        public SharpDevice Device { get; set; }
        public ShaderResourceView WhiteDefault { get; set; }
        public ITextureProvider TextureProvider { get; set; }
        public AssetFOG Fog { get; set; }
        public SceneFogState? ActiveFogState { get; set; }
        public SharpMesh Cone { get; set; }
        public SharpMesh Pyramid { get; set; }
        public SharpMesh Torus { get; set; }
        public SharpMesh Cube { get; set; }
        public List<Vector3> ConeVertices { get; set; }
        public List<Triangle> ConeTriangles { get; set; }
        public List<Vector3> PyramidVertices { get; set; }
        public List<Triangle> PyramidTriangles { get; set; }
        public List<Vector3> TorusVertices { get; set; }
        public List<Triangle> TorusTriangles { get; set; }
        public List<Vector3> CubeVertices { get; set; }
        public List<Triangle> CubeTriangles { get; set; }

        public void CalculateTransformation(IRenderableAsset asset) { }
        public void CalculateTransformation(IAssetRenderAdapter adapter) { }
        public void CalculateTransformation(Asset asset) { }
        public void SetupAsset(ISetupableAsset asset) { }
        public void SetupAsset(Action<SharpRenderer> action) { }
    }

    private sealed class StubTargetPickAdapter(uint assetId, object targetAsset, float? hitDistance, bool isSelected = false)
        : IAssetRenderAdapter, IAssetPickAdapter
    {
        public uint AssetID => assetId;
        public object TargetAsset => targetAsset;
        public bool IsSelected => isSelected;
        public bool IsJsp => false;
        public bool IsWidget => false;
        public bool IsUI => false;
        public float UiSortZ => 0f;
        public bool IsUIAsset => false;
        public Matrix World => Matrix.Identity;

        public void CalculateTransformation(SharpRenderer renderer) { }
        public bool ShouldDraw(SharpRenderer renderer) => true;
        public void Draw(SharpRenderer renderer) { }
        public bool SpecialBlendMode(SharpRenderer renderer) => false;
        public float GetDistanceFrom(Vector3 position) => 0f;
        public float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward) => 0f;
        public void UpdateMovementPreview(double frames) { }
        public void ResetMovementPreview() { }
        public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray) => hitDistance;
        public BoundingBox GetBoundingBox() => new(Vector3.Zero, Vector3.One);
    }

    private sealed class StubPickAdapterFactory(Func<AssetHost, IAssetRenderAdapter> hostAdapterFactory) : IAssetAdapterFactory
    {
        public IAssetRenderAdapter CreateRenderAdapter(Asset asset, AssetRenderer assetRenderer, IArchiveContext archiveContext) => null;
        public IAssetPickAdapter CreatePickAdapter(Asset asset, IAssetRenderAdapter renderAdapter) => renderAdapter as IAssetPickAdapter;
        public IModelResourceAdapter CreateModelAdapter(Asset asset) => null;
        public Action<SharpRenderer> CreateSetupAction(Asset asset) => null;
        public IAssetRenderAdapter CreateRenderAdapter(AssetHost host, AssetRenderer assetRenderer, IArchiveContext archiveContext) => hostAdapterFactory(host);
        public IAssetPickAdapter CreatePickAdapter(AssetHost host, IAssetRenderAdapter renderAdapter) => renderAdapter as IAssetPickAdapter;
    }

    private sealed class FakeArchiveEditor(string name, params AssetHost[] hosts)
    {
        public string Name { get; } = name;
        public List<AssetHost> Hosts { get; } = [.. hosts];
        public List<AssetHost> SelectedCalls { get; } = [];
        public List<(bool Add, bool Toggle)> ModifierCalls { get; } = [];
        public List<uint?> RemovedAssetIds { get; } = [];

        public bool ContainsHost(AssetHost host) => Hosts.Any(h => ReferenceEquals(h, host));
        public bool ContainsLegacyAsset(Asset asset) => Hosts.Any(h => ReferenceEquals(h.LegacyAsset, asset));
        public bool ContainsId(uint id) => Hosts.Any(h => h.AssetID == id);
        public AssetHost TryGetHost(uint id) => Hosts.FirstOrDefault(h => h.AssetID == id);
    }

    [Fact]
    public void DuplicateIdEvilHopHosts_ClickAndCtrlShiftClick_TargetOnlyClickedArchiveEditor()
    {
        const uint sharedId = 0x12345678u;
        AssetHost firstHost = AssetHost.FromEvilHop(
            new SimpleObjectAsset { Id = new AssetId(sharedId), Name = "DUP_FIRST" },
            GameVersion.BFBB,
            Platform.GameCube);
        AssetHost secondHost = AssetHost.FromEvilHop(
            new SimpleObjectAsset { Id = new AssetId(sharedId), Name = "DUP_SECOND" },
            GameVersion.BFBB,
            Platform.GameCube);

        var firstEditor = new FakeArchiveEditor("Archive1", firstHost);
        var secondEditor = new FakeArchiveEditor("Archive2", secondHost);
        var editors = new[] { firstEditor, secondEditor };

        var factory = new StubPickAdapterFactory(host => new StubTargetPickAdapter(host.AssetID, host, hitDistance: 4.0f));
        var assetRenderer = new AssetRenderer(new HeadlessRenderContext(), findWhoTargets: null, adapterFactory: factory);
        assetRenderer.AddHostToRenderable(secondHost);

        bool hasHit = assetRenderer.TryGetClickedHost(
            null,
            new Ray(Vector3.Zero, Vector3.UnitZ),
            selectionFilter: null,
            out uint clickedId,
            out AssetHost clickedHost,
            out Asset clickedLegacyAsset);

        Assert.True(hasHit);
        Assert.Equal(sharedId, clickedId);
        Assert.Same(secondHost, clickedHost);
        Assert.Null(clickedLegacyAsset);

        bool assetFallbackCalled = false;
        bool idFallbackCalled = false;

        bool dispatched = ViewportPickingDispatcher.DispatchClickSelection(
            new ViewportPickResult(hasHit, clickedId, clickedHost, clickedLegacyAsset),
            addToSelection: false,
            toggleSelection: false,
            editors,
            host => editors.FirstOrDefault(e => e.ContainsHost(host)),
            asset => { assetFallbackCalled = true; return editors.FirstOrDefault(e => e.ContainsLegacyAsset(asset)); },
            id => { idFallbackCalled = true; return editors.FirstOrDefault(e => e.ContainsId(id)); },
            (editor, id) => editor.TryGetHost(id),
            (editor, id) => editor.RemovedAssetIds.Add(id),
            (editor, host, add, toggle) => { editor.SelectedCalls.Add(host); editor.ModifierCalls.Add((add, toggle)); });

        Assert.True(dispatched);
        Assert.False(assetFallbackCalled);
        Assert.False(idFallbackCalled);
        Assert.Single(firstEditor.SelectedCalls);
        Assert.Null(firstEditor.SelectedCalls[0]);
        Assert.Single(secondEditor.SelectedCalls);
        Assert.Same(secondHost, secondEditor.SelectedCalls[0]);

        // Ctrl+Shift click removes only the second archive's selection
        bool removeDispatched = ViewportPickingDispatcher.DispatchClickSelection(
            new ViewportPickResult(hasHit, clickedId, clickedHost, clickedLegacyAsset),
            addToSelection: true,
            toggleSelection: true,
            editors,
            host => editors.FirstOrDefault(e => e.ContainsHost(host)),
            asset => editors.FirstOrDefault(e => e.ContainsLegacyAsset(asset)),
            id => editors.FirstOrDefault(e => e.ContainsId(id)),
            (editor, id) => editor.TryGetHost(id),
            (editor, id) => editor.RemovedAssetIds.Add(id),
            (editor, host, add, toggle) => editor.SelectedCalls.Add(host));

        Assert.True(removeDispatched);
        Assert.Single(firstEditor.RemovedAssetIds);
        Assert.Null(firstEditor.RemovedAssetIds[0]);
        Assert.Single(secondEditor.RemovedAssetIds);
        Assert.Equal(sharedId, secondEditor.RemovedAssetIds[0]);
    }

    [Fact]
    public void TryGetClickedHost_DoesNotSkipLegacyNonPositionableAssets_AssetWIRE_And_AssetSPLN()
    {
        var wire = (AssetWIRE)RuntimeHelpers.GetUninitializedObject(typeof(AssetWIRE));
        wire.assetID = 0x20000001u;
        wire.assetType = AssetType.Wireframe;
        wire.assetName = "TEST_WIRE";
        var spln = (AssetSPLN)RuntimeHelpers.GetUninitializedObject(typeof(AssetSPLN));
        spln.assetID = 0x20000002u;
        spln.assetType = AssetType.Spline;
        spln.assetName = "TEST_SPLN";

        Assert.False(wire is IPositionableAsset);
        Assert.False(spln is IPositionableAsset);

        AssetHost wireHost = AssetHost.FromLegacy(wire, Platform.GameCube);
        AssetHost splnHost = AssetHost.FromLegacy(spln, Platform.GameCube);

        var distances = new Dictionary<uint, float?>
        {
            [wire.assetID] = 8.0f,
            [spln.assetID] = 3.5f
        };
        var factory = new StubPickAdapterFactory(host =>
            new StubTargetPickAdapter(host.AssetID, host.LegacyAsset, distances[host.AssetID]));
        var assetRenderer = new AssetRenderer(new HeadlessRenderContext(), findWhoTargets: null, adapterFactory: factory);
        assetRenderer.AddHostToRenderable(wireHost);
        assetRenderer.AddHostToRenderable(splnHost);

        // Nearest is AssetSPLN
        bool splnHit = assetRenderer.TryGetClickedHost(
            null,
            new Ray(Vector3.Zero, Vector3.UnitZ),
            selectionFilter: null,
            out uint splnId,
            out AssetHost splnClickedHost,
            out Asset splnLegacy);

        Assert.True(splnHit);
        Assert.Equal(spln.assetID, splnId);
        Assert.Null(splnClickedHost);
        Assert.Same(spln, splnLegacy);

        // Removing SPLN leaves AssetWIRE pickable
        assetRenderer.RemoveHostFromRenderable(splnHost);
        bool wireHit = assetRenderer.TryGetClickedHost(
            null,
            new Ray(Vector3.Zero, Vector3.UnitZ),
            selectionFilter: null,
            out uint wireId,
            out AssetHost wireClickedHost,
            out Asset wireLegacy);

        Assert.True(wireHit);
        Assert.Equal(wire.assetID, wireId);
        Assert.Null(wireClickedHost);
        Assert.Same(wire, wireLegacy);
    }

    [Fact]
    public void DispatchClickSelection_LegacyNonHostFallback_PrefersAssetOverId_AndFallsBackToIdWhenLegacyAssetNull()
    {
        const uint sharedId = 0x30000001u;
        var wire1 = (AssetWIRE)RuntimeHelpers.GetUninitializedObject(typeof(AssetWIRE));
        wire1.assetID = sharedId;
        wire1.assetType = AssetType.Wireframe;
        wire1.assetName = "DUP_WIRE_1";
        var wire2 = (AssetWIRE)RuntimeHelpers.GetUninitializedObject(typeof(AssetWIRE));
        wire2.assetID = sharedId;
        wire2.assetType = AssetType.Wireframe;
        wire2.assetName = "DUP_WIRE_2";

        AssetHost host1 = AssetHost.FromLegacy(wire1, Platform.GameCube);
        AssetHost host2 = AssetHost.FromLegacy(wire2, Platform.GameCube);

        var editor1 = new FakeArchiveEditor("Archive1", host1);
        var editor2 = new FakeArchiveEditor("Archive2", host2);
        var editors = new[] { editor1, editor2 };

        // 1. LegacyAsset present, Host null -> resolves editor2 by Asset reference without using uint fallback
        bool idFallbackCalled = false;
        bool dispatchedLegacy = ViewportPickingDispatcher.DispatchClickSelection(
            new ViewportPickResult(HasHit: true, AssetId: sharedId, Host: null, LegacyAsset: wire2),
            addToSelection: false,
            toggleSelection: false,
            editors,
            host => editors.FirstOrDefault(e => e.ContainsHost(host)),
            asset => editors.FirstOrDefault(e => e.ContainsLegacyAsset(asset)),
            id => { idFallbackCalled = true; return editors.FirstOrDefault(e => e.ContainsId(id)); },
            (editor, id) => editor.TryGetHost(id),
            (editor, id) => editor.RemovedAssetIds.Add(id),
            (editor, host, add, toggle) => editor.SelectedCalls.Add(host));

        Assert.True(dispatchedLegacy);
        Assert.False(idFallbackCalled);
        Assert.Null(editor1.SelectedCalls[0]);
        Assert.Same(host2, editor2.SelectedCalls[0]);

        // 2. Both Host and LegacyAsset null -> falls back to uint ID lookup
        bool dispatchedIdFallback = ViewportPickingDispatcher.DispatchClickSelection(
            new ViewportPickResult(HasHit: true, AssetId: sharedId, Host: null, LegacyAsset: null),
            addToSelection: false,
            toggleSelection: false,
            editors,
            host => editors.FirstOrDefault(e => e.ContainsHost(host)),
            asset => editors.FirstOrDefault(e => e.ContainsLegacyAsset(asset)),
            id => { idFallbackCalled = true; return editors.FirstOrDefault(e => e.ContainsId(id)); },
            (editor, id) => editor.TryGetHost(id),
            (editor, id) => editor.RemovedAssetIds.Add(id),
            (editor, host, add, toggle) => editor.SelectedCalls.Add(host));

        Assert.True(dispatchedIdFallback);
        Assert.True(idFallbackCalled);
        Assert.Same(host1, editor1.SelectedCalls[1]);
        Assert.Null(editor2.SelectedCalls[1]);
    }

    [Fact]
    public void DispatchClickSelection_EmptySpaceClick_RespectsModifierKeys()
    {
        var editor = new FakeArchiveEditor("Archive1");
        var editors = new[] { editor };

        // Empty space with Shift held is a no-op
        bool shiftEmpty = ViewportPickingDispatcher.DispatchClickSelection(
            new ViewportPickResult(HasHit: false, AssetId: 0, Host: null, LegacyAsset: null),
            addToSelection: true,
            toggleSelection: false,
            editors,
            _ => null,
            _ => null,
            _ => null,
            (_, _) => null,
            (e, id) => e.RemovedAssetIds.Add(id),
            (e, host, _, _) => e.SelectedCalls.Add(host));

        Assert.False(shiftEmpty);
        Assert.Empty(editor.SelectedCalls);
        Assert.Empty(editor.RemovedAssetIds);

        // Empty space with no modifiers clears selection
        bool plainEmpty = ViewportPickingDispatcher.DispatchClickSelection(
            new ViewportPickResult(HasHit: false, AssetId: 0, Host: null, LegacyAsset: null),
            addToSelection: false,
            toggleSelection: false,
            editors,
            _ => null,
            _ => null,
            _ => null,
            (_, _) => null,
            (e, id) => e.RemovedAssetIds.Add(id),
            (e, host, _, _) => e.SelectedCalls.Add(host));

        Assert.True(plainEmpty);
        Assert.Single(editor.SelectedCalls);
        Assert.Null(editor.SelectedCalls[0]);
    }
}
