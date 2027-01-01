using EvilHop.Assets;
using EvilHop.Common;
using EvilHop.Primitives;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Gizmos;
using IndustrialPark.Undo;
using RenderWareFile;
using SharpDX;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using Asset = IndustrialPark.Assets.Asset;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialParkTest;

[Collection("SceneStateDefault")]
public class HostSelectionAndTransformAdapterTests
{
    private sealed class RecordingRenderContext : IRenderContext
    {
        public SharpDevice Device { get; set; }
        public ShaderResourceView WhiteDefault { get; set; }
        public ITextureProvider TextureProvider { get; set; }
        public AssetFOG Fog { get; set; }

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

        public List<uint> CalculatedAssetIDs { get; } = [];
        public List<Asset> CalculatedLegacyAssets { get; } = [];

        public void CalculateTransformation(IRenderableAsset asset) { }
        public void SetupAsset(ISetupableAsset asset) { }
        public void CalculateTransformation(uint assetID) => CalculatedAssetIDs.Add(assetID);
        public void CalculateTransformation(AssetHost host)
        {
            if (host != null)
                CalculatedAssetIDs.Add(host.AssetID);
        }
        public void CalculateTransformation(Asset asset)
        {
            if (asset != null)
                CalculatedLegacyAssets.Add(asset);
        }
    }

    private sealed class HostArchiveSession : IArchiveSession
    {
        private readonly HashSet<uint> assetIds = [];
        public List<AssetHost> SelectedHostList { get; } = [];
        public List<AssetHost> DependentHostsToReturn { get; } = [];
        public int BeginTransactionCount { get; private set; }
        public int EndTransactionCount { get; private set; }
        public List<(IReadOnlyList<AssetHost> Hosts, bool Hard)> HostCommits { get; } = [];
        public int CollectReferencedTransformCount { get; private set; }

        public bool HasArchive { get; set; } = true;
        public string CurrentFilePath { get; set; } = "host_test.hip";
        public string LevelName { get; set; } = "HOST";
        public GameVersion Game { get; set; } = GameVersion.BFBB;
        public Platform Platform { get; set; } = Platform.GameCube;
        public bool AutoLayers { get; set; }
        public bool UnsavedChanges { get; set; }
        public bool Targeted { get; set; }
        public bool HasSelectedAssets => SelectedHostList.Count > 0;
        public int SelectedLayerIndex { get; set; }
        public IEnumerable<Asset> Assets => SelectedHostList.Select(h => h.LegacyAsset).Where(a => a != null);
        public IEnumerable<AssetType> AssetTypes => [];
        public IEnumerable<Asset> SelectedAssets => SelectedHostList.Select(h => h.LegacyAsset).Where(a => a != null);
        public IEnumerable<AssetHost> SelectedHosts => SelectedHostList;
        public IEnumerable<uint> SelectedAssetIDs => SelectedHostList.Select(h => h.AssetID);

        public void RegisterHost(AssetHost host) => assetIds.Add(host.AssetID);
        public bool ContainsAsset(uint assetID) => assetIds.Contains(assetID);
        public bool ContainsAsset(Asset asset) => asset != null && assetIds.Contains(asset.assetID);
        public bool IsSameArchive(Archive other) => false;

        public void BeginTransaction() => BeginTransactionCount++;
        public void EndTransaction() => EndTransactionCount++;
        public IDisposable BeginTransactionScope() => new DummyDisposable();

        public void CommitAssetPropertyChanges(IEnumerable<Asset> assets, bool hard) { }

        public void CommitAssetPropertyChanges(IEnumerable<AssetHost> hosts, bool hard)
        {
            HostCommits.Add((hosts.ToList(), hard));
            UnsavedChanges = true;
        }

        public void CollectReferencedTransformAssets(
            IReadOnlySet<uint> movedAssetIDs,
            IReadOnlySet<uint> movedMarkerIDs,
            ICollection<Asset> destination)
        {
        }

        public void CollectReferencedTransformHosts(
            IReadOnlySet<uint> movedAssetIDs,
            IReadOnlySet<uint> movedMarkerIDs,
            ICollection<AssetHost> destination)
        {
            CollectReferencedTransformCount++;
            foreach (var dep in DependentHostsToReturn)
                destination.Add(dep);
        }

        public void HideAssets(IEnumerable<uint> assetIDs) { }
        public void CloseArchiveEditor() { }

        private sealed class DummyDisposable : IDisposable
        {
            public void Dispose() { }
        }
    }

    private sealed class StubHostPickAdapter : IAssetRenderAdapter, IAssetPickAdapter
    {
        private readonly AssetHost host;
        private readonly float? hitDistance;
        private readonly bool isUiAsset;

        public StubHostPickAdapter(AssetHost host, float? hitDistance, bool isUiAsset = false)
        {
            this.host = host;
            this.hitDistance = hitDistance;
            this.isUiAsset = isUiAsset;
        }

        public uint AssetID => host.AssetID;
        public object TargetAsset => host;
        public bool IsSelected => host.IsSelected;
        public bool IsJsp => false;
        public bool IsWidget => false;
        public bool IsUI => isUiAsset;
        public float UiSortZ => 0f;
        public bool IsUIAsset => isUiAsset;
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
        public BoundingBox GetBoundingBox() => new(new Vector3(-1f), new Vector3(1f));
    }

    private static AssetHost CreateEvilHopHost(
        AssetType assetType,
        uint assetId,
        string name,
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.GameCube)
    {
        var evil = EvilHopCodecParityFixtures.CreateAsset(assetType, game, platform);
        evil.Id = new AssetId(assetId);
        evil.Name = name;
        return AssetHost.FromEvilHop(evil, game, platform);
    }

    private static Ray CreatePickRay(GizmoBase gizmo)
    {
        if (gizmo is RotationGizmo)
        {
            float diag = 3f / MathF.Sqrt(2f);
            return new Ray(gizmo.Position + new Vector3(diag, 5f, diag), new Vector3(0f, -1f, 0f));
        }

        Vector3 offset = gizmo.Type is GizmoType.Z or GizmoType.MinZ or GizmoType.ScaleZ
            ? new Vector3(-10f, 0f, 0f)
            : new Vector3(0f, 0f, -10f);
        Vector3 origin = gizmo.Position + offset;
        return new Ray(origin, Vector3.Normalize(gizmo.Position - origin));
    }

    // -------------------------------------------------------------------------
    // 1. AssetSelectionManager (host-backed, LegacyAsset == null, AssetID keying)
    // -------------------------------------------------------------------------

    private sealed class StubBinaryEvilAsset(AssetType type) : EvilHop.Assets.Asset(type);

    [Fact]
    public void AssetSelectionManager_TracksEvilHopHostsKeyedByAssetID_AndDetectsTexturesByAssetType()
    {
        var previousTextureManager = Program.TextureManager;
        var renderContext = new RecordingRenderContext();
        var textureManager = new TextureManager(renderContext, () => []);
        Program.TextureManager = textureManager;

        try
        {
            var manager = new AssetSelectionManager();
            int changes = 0;
            manager.SelectionChanged += () => changes++;

            var simpHost = CreateEvilHopHost(AssetType.SimpleObject, 0x10000001u, "EVIL_SIMP");
            var duplicateIdSimpHost = CreateEvilHopHost(AssetType.SimpleObject, 0x10000001u, "EVIL_SIMP_DUP");
            var texHost = AssetHost.FromEvilHop(
                new StubBinaryEvilAsset(AssetType.Texture)
                {
                    Id = new AssetId(0x10000002u),
                    Name = "SAND_TILE.RW3"
                },
                GameVersion.BFBB,
                Platform.GameCube);

            Assert.Null(simpHost.LegacyAsset);
            Assert.Null(texHost.LegacyAsset);

            manager.SetSelected([simpHost, texHost]);

            Assert.Equal(1, changes);
            Assert.Equal(2, manager.SelectedAssetCount);
            Assert.Empty(manager.SelectedAssets);
            Assert.True(simpHost.IsSelected);
            Assert.True(texHost.IsSelected);
            Assert.Contains(0x10000001u, manager.SelectedAssetIDs);
            Assert.Contains(0x10000002u, manager.SelectedAssetIDs);
            Assert.True(textureManager.IsSelected("SAND_TILE"));

            // Selecting a different AssetHost instance with the same AssetID replaces cleanly without duplicate IDs
            manager.SetSelected([duplicateIdSimpHost, texHost]);
            Assert.Equal(2, changes);
            Assert.Equal(2, manager.SelectedAssetCount);
            Assert.False(simpHost.IsSelected);
            Assert.True(duplicateIdSimpHost.IsSelected);
            Assert.Contains(duplicateIdSimpHost, manager.SelectedHosts);
            Assert.DoesNotContain(simpHost, manager.SelectedHosts);

            // Unselecting texture host clears SelectedTextures via host.AssetType == AssetType.Texture
            manager.Unselect(texHost);
            Assert.Equal(3, changes);
            Assert.False(texHost.IsSelected);
            Assert.False(textureManager.IsSelected("SAND_TILE"));
            Assert.Equal(1, manager.SelectedAssetCount);

            manager.UnselectAll();
            Assert.Equal(4, changes);
            Assert.Equal(0, manager.SelectedAssetCount);
            Assert.False(duplicateIdSimpHost.IsSelected);
        }
        finally
        {
            Program.TextureManager = previousTextureManager;
        }
    }

    // -------------------------------------------------------------------------
    // 2. AssetRenderer.GetClickedAssetID (ID-based picking without IPositionableAsset)
    // -------------------------------------------------------------------------

    [Fact]
    public void AssetRenderer_GetClickedAssetID_PicksClosestEvilHopHostWithoutLegacyIPositionableAsset()
    {
        var renderContext = new RecordingRenderContext();
        var assetRenderer = new AssetRenderer(renderContext);

        var farHost = CreateEvilHopHost(AssetType.SimpleObject, 0x20000001u, "EVIL_FAR");
        var nearHost = CreateEvilHopHost(AssetType.SimpleObject, 0x20000002u, "EVIL_NEAR");
        nearHost.IsSelected = true;

        var farAdapter = new StubHostPickAdapter(farHost, hitDistance: 12f);
        var nearAdapter = new StubHostPickAdapter(nearHost, hitDistance: 4f);
        assetRenderer.AddRenderAdapter(farAdapter, farAdapter);
        assetRenderer.AddRenderAdapter(nearAdapter, nearAdapter);

        var ray = new Ray(new Vector3(0f, 0f, -5f), Vector3.UnitZ);

        // No filter -> picks closest EvilHop host by AssetID
        Assert.Equal(nearHost.AssetID, assetRenderer.GetClickedAssetID(null, ray, selectionFilter: null));

        // Unselected filter -> skips selected nearHost and picks farHost
        Assert.Equal(farHost.AssetID, assetRenderer.GetClickedAssetID(null, ray, selectionFilter: false));

        // Selected filter -> picks nearHost
        Assert.Equal(nearHost.AssetID, assetRenderer.GetClickedAssetID(null, ray, selectionFilter: true));
    }

    // -------------------------------------------------------------------------
    // 3. IAssetTransformAdapter & GizmoPlacementCalculator classification
    // -------------------------------------------------------------------------

    [Fact]
    public void TransformAdapterFactory_AndPlacementCalculator_ClassifyEvilHopSpatialCapabilities()
    {
        var factory = DefaultAssetTransformAdapterFactory.Instance;

        var simpHost = CreateEvilHopHost(AssetType.SimpleObject, 0x30000001u, "EVIL_SIMP");
        var boxTrigHost = CreateEvilHopHost(AssetType.Trigger, 0x30000002u, "EVIL_TRIG_BOX");
        ((TriggerAsset)boxTrigHost.EvilHopAsset).Kind = TriggerAsset.Shape.Box;
        var sphereTrigHost = CreateEvilHopHost(AssetType.Trigger, 0x30000003u, "EVIL_TRIG_SPHERE");
        ((TriggerAsset)sphereTrigHost.EvilHopAsset).Kind = TriggerAsset.Shape.Sphere;
        var boxVoluHost = CreateEvilHopHost(AssetType.Volume, 0x30000004u, "EVIL_VOLU_BOX");
        ((VolumeAsset)boxVoluHost.EvilHopAsset).Shape = new VolumeAsset.Bound.Box { Lower = new NumVector3(-2, -2, -2), Upper = new NumVector3(2, 2, 2) };
        var camHost = CreateEvilHopHost(AssetType.Camera, 0x30000005u, "EVIL_CAM");
        var uiHost = CreateEvilHopHost(AssetType.UI, 0x30000006u, "EVIL_UI");
        var mrkrHost = CreateEvilHopHost(AssetType.Marker, 0x30000007u, "EVIL_MRKR");
        var sfxHost = CreateEvilHopHost(AssetType.SoundFX, 0x30000008u, "EVIL_SFX");
        var evilSfx = (SoundFXAsset)sfxHost.EvilHopAsset;
        evilSfx.Positional = true;
        evilSfx.PlayFromEntity = false;
        var non3dSfxHost = CreateEvilHopHost(AssetType.SoundFX, 0x30000009u, "EVIL_SFX_2D");
        ((SoundFXAsset)non3dSfxHost.EvilHopAsset).Positional = false;
        var dtrkHost = CreateEvilHopHost(AssetType.DashTrack, 0x3000000Au, "EVIL_DTRK", GameVersion.Incredibles);

        var simpAdapter = factory.CreateTransformAdapter(simpHost);
        Assert.NotNull(simpAdapter);
        Assert.True(simpAdapter.CanMove);
        Assert.True(simpAdapter.CanRotate);
        Assert.True(simpAdapter.CanScale);
        Assert.False(simpAdapter.HasBoxBounds);
        Assert.False(simpAdapter.IsCamera);
        Assert.False(simpAdapter.IsUiAsset);
        Assert.False(simpAdapter.IsMarker);

        var boxTrigAdapter = factory.CreateTransformAdapter(boxTrigHost);
        Assert.True(boxTrigAdapter.HasBoxBounds);
        Assert.False(boxTrigAdapter.SyncTriggerMinimumWithPosition);

        var sphereTrigAdapter = factory.CreateTransformAdapter(sphereTrigHost);
        Assert.False(sphereTrigAdapter.HasBoxBounds);
        Assert.True(sphereTrigAdapter.SyncTriggerMinimumWithPosition);

        var boxVoluAdapter = factory.CreateTransformAdapter(boxVoluHost);
        Assert.True(boxVoluAdapter.CanMove);
        Assert.True(boxVoluAdapter.HasBoxBounds);
        Assert.False(boxVoluAdapter.CanRotate);

        var camAdapter = factory.CreateTransformAdapter(camHost);
        Assert.True(camAdapter.CanMove);
        Assert.True(camAdapter.IsCamera);
        Assert.False(camAdapter.CanRotate);

        var uiAdapter = factory.CreateTransformAdapter(uiHost);
        Assert.True(uiAdapter.IsUiAsset);

        var mrkrAdapter = factory.CreateTransformAdapter(mrkrHost);
        Assert.True(mrkrAdapter.IsMarker);

        var sfxAdapter = factory.CreateTransformAdapter(sfxHost);
        Assert.True(sfxAdapter.CanMove);
        Assert.True(sfxAdapter.CanScale);

        var non3dSfxAdapter = factory.CreateTransformAdapter(non3dSfxHost);
        Assert.False(non3dSfxAdapter.CanMove);
        Assert.False(non3dSfxAdapter.CanScale);

        var dtrkAdapter = factory.CreateTransformAdapter(dtrkHost);
        Assert.False(dtrkAdapter.CanMove);

        // Placement calculator classifies and places box gizmos for EvilHop TriggerAsset Box
        var calculator = new GizmoPlacementCalculator();
        calculator.RefreshSelectedHosts([boxTrigHost]);
        var localGizmos = calculator.UpdateActiveGizmos(GizmoMode.PositionLocal, new Vector3(0f, 0f, -10f), out _);
        Assert.NotNull(localGizmos);
        Assert.Equal(6, localGizmos.Length);
        Assert.True(calculator.IsTriggerGizmo);
    }

    // -------------------------------------------------------------------------
    // 4. GizmoManager / GizmoDragSession / GizmoTransformEngine on EvilHop hosts
    // -------------------------------------------------------------------------

    [Fact]
    public void GizmoManager_DragEvilHopSimpleObject_UpdatesTransformRefreshesByIDAndCommitsSingleTransaction()
    {
        var renderContext = new RecordingRenderContext();
        var session = new HostArchiveSession();

        var simpHost = CreateEvilHopHost(AssetType.SimpleObject, 0x40000001u, "DRAG_EVIL_SIMP");
        var simp = (SimpleObjectAsset)simpHost.EvilHopAsset;
        simp.Position = new NumVector3(2f, 3f, 4f);
        simp.Angle = NumVector3.Zero;
        simp.Scale = NumVector3.One;

        var depSfxHost = CreateEvilHopHost(AssetType.SoundFX, 0x40000002u, "DEP_EVIL_SFX");
        session.SelectedHostList.Add(simpHost);
        session.RegisterHost(simpHost);
        session.DependentHostsToReturn.Add(depSfxHost);

        var manager = new GizmoManager(
            getSelectedHosts: () => session.SelectedHosts,
            grid: Vector3.One,
            renderContext: renderContext,
            getArchiveSessions: () => [session])
        {
            CurrentGizmoMode = GizmoMode.Position
        };

        var gizmos = manager.UpdateActiveGizmos(new Vector3(2f, 3f, -8f), out _);
        Assert.NotNull(gizmos);

        var xGizmo = gizmos[0];
        Assert.Equal(GizmoType.X, xGizmo.Type);
        manager.TrySelectGizmo(CreatePickRay(xGizmo));
        Assert.True(manager.IsMovingGizmo);

        manager.MouseMoveGizmos(Matrix.Identity, deltaX: 10, deltaY: 0, grid: true);
        Assert.Equal(3f, simp.Position.X, 3);
        Assert.Contains(simpHost.AssetID, renderContext.CalculatedAssetIDs);
        Assert.Contains(depSfxHost.AssetID, renderContext.CalculatedAssetIDs);

        manager.FinishGizmoMovement();

        Assert.False(manager.IsMovingGizmo);
        Assert.Equal(1, session.BeginTransactionCount);
        Assert.Equal(1, session.EndTransactionCount);
        Assert.Single(session.HostCommits);
        Assert.False(session.HostCommits[0].Hard);
        Assert.Contains(simpHost, session.HostCommits[0].Hosts);
    }

    [Fact]
    public void GizmoManager_EvilHopSpecialCases_UiInvertedY_RotationRadians_CameraOrientation_AndBoxBounds()
    {
        var renderContext = new RecordingRenderContext();

        // 1. UIAsset inverted Y movement
        var uiHost = CreateEvilHopHost(AssetType.UI, 0x41000001u, "EVIL_UI_MOVE");
        var ui = (UIAsset)uiHost.EvilHopAsset;
        ui.Position = new NumVector3(0f, 10f, 0f);

        var uiManager = new GizmoManager(() => [uiHost], Vector3.One, renderContext: renderContext)
        {
            CurrentGizmoMode = GizmoMode.Position
        };
        var uiGizmos = uiManager.UpdateActiveGizmos(new Vector3(0f, 10f, -12f), out _);
        Assert.NotNull(uiGizmos);
        uiManager.TrySelectGizmo(CreatePickRay(uiGizmos[1])); // Y axis
        uiManager.MouseMoveGizmos(Matrix.Identity, deltaX: 0, deltaY: -10, grid: false); // screen up -> +Y world -> inverted -Y for UI
        Assert.True(ui.Position.Y < 10f);
        uiManager.FinishGizmoMovement();

        // 2. EntityAsset rotation stores radians while gizmo operates in degrees
        var rotHost = CreateEvilHopHost(AssetType.SimpleObject, 0x41000002u, "EVIL_ROT_SIMP");
        var rotEntity = (SimpleObjectAsset)rotHost.EvilHopAsset;
        rotEntity.Position = NumVector3.Zero;
        rotEntity.Angle = NumVector3.Zero;

        var rotManager = new GizmoManager(() => [rotHost], Vector3.One, renderContext: renderContext)
        {
            CurrentGizmoMode = GizmoMode.Rotation,
            RotationGizmoLocalAxis = false
        };
        var rotGizmos = rotManager.UpdateActiveGizmos(new Vector3(0f, 0f, -12f), out _);
        Assert.NotNull(rotGizmos);
        rotManager.TrySelectGizmo(CreatePickRay(rotGizmos[0])); // Yaw
        rotManager.MouseMoveGizmos(Matrix.Identity, deltaX: 90, deltaY: 0, grid: false);
        Assert.Equal(MathUtil.DegreesToRadians(90f), rotEntity.Angle.X, 3);
        rotManager.FinishGizmoMovement();

        // 3. CameraAsset orientation rotation updates Forward/Up/Left
        var camHost = CreateEvilHopHost(AssetType.Camera, 0x41000003u, "EVIL_ROT_CAM");
        var cam = (CameraAsset)camHost.EvilHopAsset;
        cam.Position = NumVector3.Zero;
        cam.Forward = new NumVector3(0f, 0f, 1f);
        cam.Up = new NumVector3(0f, 1f, 0f);
        cam.Left = new NumVector3(1f, 0f, 0f);

        var camManager = new GizmoManager(() => [camHost], Vector3.One, renderContext: renderContext)
        {
            CurrentGizmoMode = GizmoMode.Rotation,
            RotationGizmoLocalAxis = true
        };
        var camGizmos = camManager.UpdateActiveGizmos(new Vector3(0f, 0f, -12f), out _);
        Assert.NotNull(camGizmos);
        camManager.TrySelectGizmo(CreatePickRay(camGizmos[0])); // Yaw around Up
        camManager.MouseMoveGizmos(Matrix.Identity, deltaX: 90, deltaY: 0, grid: false);
        Assert.InRange(MathF.Abs(cam.Forward.Z), 0f, 1e-3f);
        Assert.InRange(MathF.Abs(MathF.Abs(cam.Forward.X) - 1f), 0f, 1e-3f);
        camManager.FinishGizmoMovement();

        // 4. VolumeAsset Box local-position drag updates Upper X bound cleanly
        var voluHost = CreateEvilHopHost(AssetType.Volume, 0x41000004u, "EVIL_VOLU_DRAG");
        var volu = (VolumeAsset)voluHost.EvilHopAsset;
        var box = new VolumeAsset.Bound.Box { Lower = new NumVector3(-2f, -2f, -2f), Upper = new NumVector3(2f, 2f, 2f) };
        volu.Shape = box;

        var voluManager = new GizmoManager(() => [voluHost], Vector3.One, renderContext: renderContext)
        {
            CurrentGizmoMode = GizmoMode.PositionLocal
        };
        var voluGizmos = voluManager.UpdateActiveGizmos(new Vector3(0f, 0f, -12f), out _);
        Assert.NotNull(voluGizmos);
        Assert.Equal(6, voluGizmos.Length);
        voluManager.TrySelectGizmo(CreatePickRay(voluGizmos[0])); // Max X handle
        voluManager.MouseMoveGizmos(Matrix.Identity, deltaX: 10, deltaY: 0, grid: false);
        Assert.Equal(3f, box.Upper.X, 3);
        Assert.Equal(-2f, box.Lower.X, 3);
        voluManager.FinishGizmoMovement();
    }

    [Fact]
    public void GizmoManager_MixedLegacyAndEvilHopSelection_MovesAndCommitsBothInOneTransaction()
    {
        var renderContext = new RecordingRenderContext();
        var session = new HostArchiveSession();

        var evilHost = CreateEvilHopHost(AssetType.SimpleObject, 0x42000001u, "MIXED_EVIL_SIMP");
        var evilSimp = (SimpleObjectAsset)evilHost.EvilHopAsset;
        evilSimp.Position = new NumVector3(0f, 0f, 0f);

        var legacySimp = new AssetSIMP("MIXED_LEGACY_SIMP", new Vector3(4f, 0f, 0f), AssetTemplate.Null);
        var legacyHost = AssetHost.FromLegacy(legacySimp, Platform.GameCube);

        session.SelectedHostList.Add(evilHost);
        session.SelectedHostList.Add(legacyHost);
        session.RegisterHost(evilHost);
        session.RegisterHost(legacyHost);

        var manager = new GizmoManager(
            getSelectedHosts: () => session.SelectedHosts,
            grid: Vector3.One,
            renderContext: renderContext,
            getArchiveSessions: () => [session])
        {
            CurrentGizmoMode = GizmoMode.Position
        };

        var gizmos = manager.UpdateActiveGizmos(new Vector3(2f, 0f, -12f), out _);
        Assert.NotNull(gizmos);
        manager.TrySelectGizmo(CreatePickRay(gizmos[0]));
        manager.MouseMoveGizmos(Matrix.Identity, deltaX: 10, deltaY: 0, grid: false);
        manager.FinishGizmoMovement();

        Assert.Equal(1f, evilSimp.Position.X, 3);
        Assert.Equal(5f, (float)legacySimp.PositionX, 3);
        Assert.Single(session.HostCommits);
        Assert.Equal(2, session.HostCommits[0].Hosts.Count);
        Assert.Contains(evilHost, session.HostCommits[0].Hosts);
        Assert.Contains(legacyHost, session.HostCommits[0].Hosts);
    }

    [Fact]
    public void GizmoTransformMath_CollectReferencedTransformHosts_FindsEvilHopSfxAndTeleportDependents()
    {
        var simpHost = CreateEvilHopHost(AssetType.SimpleObject, 0x43000001u, "MOVED_SIMP");
        var markerHost = CreateEvilHopHost(AssetType.Marker, 0x43000002u, "MOVED_MRKR");

        var attachedSfxHost = CreateEvilHopHost(AssetType.SoundFX, 0x43000003u, "ATTACHED_SFX");
        var attachedSfx = (SoundFXAsset)attachedSfxHost.EvilHopAsset;
        attachedSfx.Positional = true;
        attachedSfx.PlayFromEntity = true;
        attachedSfx.AttachId = new AssetId(simpHost.AssetID);

        var detachedSfxHost = CreateEvilHopHost(AssetType.SoundFX, 0x43000004u, "DETACHED_SFX");
        var detachedSfx = (SoundFXAsset)detachedSfxHost.EvilHopAsset;
        detachedSfx.Positional = true;
        detachedSfx.PlayFromEntity = false;
        detachedSfx.AttachId = new AssetId(simpHost.AssetID);

        var teleportAsset = (TeleportDynamicAsset)EvilHopCodecParityFixtures.CreateDynamicAsset(
            DynamicKind.Teleport, GameVersion.BFBB, version: 2, Platform.GameCube);
        teleportAsset.Id = new AssetId(0x43000005u);
        teleportAsset.Name = "MARKER_TELEPORT";
        teleportAsset.MarkerId = new AssetId(markerHost.AssetID);
        var teleportHost = AssetHost.FromEvilHop(teleportAsset, GameVersion.BFBB, Platform.GameCube);

        var dependents = new List<AssetHost>();
        GizmoTransformMath.CollectReferencedTransformHosts(
            [simpHost, markerHost, attachedSfxHost, detachedSfxHost, teleportHost],
            new HashSet<uint> { simpHost.AssetID, markerHost.AssetID },
            new HashSet<uint> { markerHost.AssetID },
            dependents);

        Assert.Equal(2, dependents.Count);
        Assert.Contains(attachedSfxHost, dependents);
        Assert.Contains(teleportHost, dependents);
        Assert.DoesNotContain(detachedSfxHost, dependents);
    }

    // -------------------------------------------------------------------------
    // 5. AssetHistoryManager undo snapshot flushing for EvilHop spatial hosts
    // -------------------------------------------------------------------------

    [Fact]
    public void AssetHistoryManager_FlushesAndUndoesEvilHopSpatialHostTransformChanges()
    {
        var archive = new Archive(
            Platform.GameCube,
            GameVersion.BFBB,
            new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            "2025-01-01",
            autoLayers: true,
            addDefaultAssets: false,
            subscriptions: false,
            host: HeadlessArchiveHost.Instance);

        var simpHost = CreateEvilHopHost(AssetType.SimpleObject, 0x50000001u, "UNDO_EVIL_SIMP");
        var simp = (SimpleObjectAsset)simpHost.EvilHopAsset;
        simp.Position = new NumVector3(1f, 2f, 3f);

        int layer = archive.GetOrCreateLayerOfType(LayerType.Default);
        archive.AddNewAssetHost(simpHost, layer);

        var undoBuffer = new UndoBuffer();
        using var historyManager = new AssetHistoryManager(archive, undoBuffer);

        historyManager.AddAsset(simpHost);

        // Unchanged host is skipped
        historyManager.FlushChangesToUndoBuffer(null, simpHost, hard: true);
        Assert.False(undoBuffer.CanUndo);

        // Mutate spatial transform and flush
        simp.Position = new NumVector3(10f, 20f, 30f);
        historyManager.FlushChangesToUndoBuffer(null, simpHost, hard: true);
        Assert.True(undoBuffer.CanUndo);

        // Verify AssetDataSwappedAction resolved AssetName from AssetHost (LegacyAsset == null)
        Assert.Null(simpHost.LegacyAsset);
        Assert.Contains("UNDO_EVIL_SIMP", undoBuffer.ToString());

        // Undo restores original position
        undoBuffer.Undo();
        Assert.True(archive.TryGetHost(simpHost.AssetID, out var undoneHost));
        var undoneAdapter = DefaultAssetTransformAdapterFactory.Instance.CreateTransformAdapter(undoneHost);
        Assert.NotNull(undoneAdapter);
        Assert.Equal(new Vector3(1f, 2f, 3f), undoneAdapter.Position);

        // Redo reapplies moved position
        undoBuffer.Redo();
        Assert.True(archive.TryGetHost(simpHost.AssetID, out var redoneHost));
        var redoneAdapter = DefaultAssetTransformAdapterFactory.Instance.CreateTransformAdapter(redoneHost);
        Assert.NotNull(redoneAdapter);
        Assert.Equal(new Vector3(10f, 20f, 30f), redoneAdapter.Position);
    }

    // -------------------------------------------------------------------------
    // 6. Camera rotation guards, box Position writes, radius clamping & CanScale
    // -------------------------------------------------------------------------

    private static void AssertFiniteVector(Vector3 v)
    {
        Assert.True(float.IsFinite(v.X));
        Assert.True(float.IsFinite(v.Y));
        Assert.True(float.IsFinite(v.Z));
    }

    [Fact]
    public void CameraTransformAdapters_GuardZeroLengthAndCollinearVectors_AndPreserveValidRotations()
    {
        var factory = DefaultAssetTransformAdapterFactory.Instance;

        // EvilHop CameraAsset
        var evilCamHost = CreateEvilHopHost(AssetType.Camera, 0x60000001u, "EVIL_GUARD_CAM");
        var evilCam = (CameraAsset)evilCamHost.EvilHopAsset;
        var evilAdapter = factory.CreateTransformAdapter(evilCamHost);
        Assert.NotNull(evilAdapter);

        // Zero-length forward -> GetRotationMatrix returns Identity and ApplyCameraRotation leaves orientation unchanged
        evilCam.Forward = NumVector3.Zero;
        evilCam.Up = new NumVector3(0f, 1f, 0f);
        evilCam.Left = new NumVector3(1f, 0f, 0f);
        Assert.Equal(Matrix.Identity, evilAdapter.GetRotationMatrix());
        evilAdapter.ApplyCameraRotation(Vector3.Zero, Vector3.UnitY, Vector3.UnitY, 45f);
        Assert.Equal(NumVector3.Zero, evilCam.Forward);
        Assert.Equal(new NumVector3(0f, 1f, 0f), evilCam.Up);
        Assert.Equal(new NumVector3(1f, 0f, 0f), evilCam.Left);

        // Collinear forward and up -> GetRotationMatrix returns Identity and ApplyCameraRotation leaves orientation unchanged
        evilCam.Forward = new NumVector3(0f, 1f, 0f);
        evilCam.Up = new NumVector3(0f, -1f, 0f);
        evilCam.Left = new NumVector3(1f, 0f, 0f);
        Assert.Equal(Matrix.Identity, evilAdapter.GetRotationMatrix());
        evilAdapter.ApplyCameraRotation(Vector3.UnitY, -Vector3.UnitY, Vector3.UnitX, 30f);
        Assert.Equal(new NumVector3(0f, 1f, 0f), evilCam.Forward);
        Assert.Equal(new NumVector3(0f, -1f, 0f), evilCam.Up);
        Assert.Equal(new NumVector3(1f, 0f, 0f), evilCam.Left);

        // Valid camera with degenerate axis or non-finite angle -> leaves orientation unchanged
        evilCam.Forward = new NumVector3(0f, 0f, 1f);
        evilCam.Up = new NumVector3(0f, 1f, 0f);
        evilCam.Left = new NumVector3(1f, 0f, 0f);
        evilAdapter.ApplyCameraRotation(Vector3.UnitZ, Vector3.UnitY, Vector3.Zero, 90f);
        evilAdapter.ApplyCameraRotation(Vector3.UnitZ, Vector3.UnitY, Vector3.UnitY, float.NaN);
        evilAdapter.ApplyCameraRotation(Vector3.UnitZ, Vector3.UnitY, Vector3.UnitY, float.PositiveInfinity);
        Assert.Equal(new NumVector3(0f, 0f, 1f), evilCam.Forward);
        Assert.Equal(new NumVector3(0f, 1f, 0f), evilCam.Up);
        Assert.Equal(new NumVector3(1f, 0f, 0f), evilCam.Left);

        // Valid rotation still works
        evilAdapter.ApplyCameraRotation(Vector3.UnitZ, Vector3.UnitY, Vector3.UnitY, 90f);
        var (evilForward, evilUp, evilLeft) = evilAdapter.GetCameraOrientation();
        AssertFiniteVector(evilForward);
        AssertFiniteVector(evilUp);
        AssertFiniteVector(evilLeft);
        Assert.InRange(MathF.Abs(evilForward.Z), 0f, 1e-3f);
        Assert.InRange(MathF.Abs(MathF.Abs(evilForward.X) - 1f), 0f, 1e-3f);

        // Legacy AssetCAM via LegacyAssetTransformAdapter
        var legacyCam = new AssetCAM("LEGACY_GUARD_CAM", Vector3.Zero, AssetTemplate.Null);
        var legacyCamHost = AssetHost.FromLegacy(legacyCam, Platform.GameCube);
        var legacyAdapter = factory.CreateTransformAdapter(legacyCamHost);
        Assert.NotNull(legacyAdapter);

        // Zero-length forward -> Identity & unchanged
        legacyCam.NormalizedForwardX = 0f;
        legacyCam.NormalizedForwardY = 0f;
        legacyCam.NormalizedForwardZ = 0f;
        legacyCam.NormalizedUpX = 0f;
        legacyCam.NormalizedUpY = 1f;
        legacyCam.NormalizedUpZ = 0f;
        legacyCam.NormalizedLeftX = 1f;
        legacyCam.NormalizedLeftY = 0f;
        legacyCam.NormalizedLeftZ = 0f;
        Assert.Equal(Matrix.Identity, legacyAdapter.GetRotationMatrix());
        legacyAdapter.ApplyCameraRotation(Vector3.Zero, Vector3.UnitY, Vector3.UnitY, 45f);
        Assert.Equal((Vector3.Zero, Vector3.UnitY, Vector3.UnitX), legacyAdapter.GetCameraOrientation());

        // Collinear forward and up -> Identity & unchanged
        legacyCam.NormalizedForwardX = 0f;
        legacyCam.NormalizedForwardY = 1f;
        legacyCam.NormalizedForwardZ = 0f;
        legacyCam.NormalizedUpX = 0f;
        legacyCam.NormalizedUpY = 1f;
        legacyCam.NormalizedUpZ = 0f;
        Assert.Equal(Matrix.Identity, legacyAdapter.GetRotationMatrix());
        legacyAdapter.ApplyCameraRotation(Vector3.UnitY, Vector3.UnitY, Vector3.UnitX, 30f);
        Assert.Equal((Vector3.UnitY, Vector3.UnitY, Vector3.UnitX), legacyAdapter.GetCameraOrientation());

        // Valid legacy camera with zero axis or NaN angle -> unchanged
        legacyCam.NormalizedForwardX = 0f;
        legacyCam.NormalizedForwardY = 0f;
        legacyCam.NormalizedForwardZ = 1f;
        legacyCam.NormalizedUpX = 0f;
        legacyCam.NormalizedUpY = 1f;
        legacyCam.NormalizedUpZ = 0f;
        legacyCam.NormalizedLeftX = 1f;
        legacyCam.NormalizedLeftY = 0f;
        legacyCam.NormalizedLeftZ = 0f;
        legacyAdapter.ApplyCameraRotation(Vector3.UnitZ, Vector3.UnitY, Vector3.Zero, 90f);
        legacyAdapter.ApplyCameraRotation(Vector3.UnitZ, Vector3.UnitY, Vector3.UnitY, float.NaN);
        Assert.Equal((Vector3.UnitZ, Vector3.UnitY, Vector3.UnitX), legacyAdapter.GetCameraOrientation());

        // Valid rotation still works and matches EvilHop
        legacyAdapter.ApplyCameraRotation(Vector3.UnitZ, Vector3.UnitY, Vector3.UnitY, 90f);
        var (legacyForward, legacyUp, legacyLeft) = legacyAdapter.GetCameraOrientation();
        AssertFiniteVector(legacyForward);
        AssertFiniteVector(legacyUp);
        AssertFiniteVector(legacyLeft);
        Assert.Equal(evilForward.X, legacyForward.X, 4);
        Assert.Equal(evilForward.Y, legacyForward.Y, 4);
        Assert.Equal(evilForward.Z, legacyForward.Z, 4);
        Assert.Equal(evilUp.X, legacyUp.X, 4);
        Assert.Equal(evilUp.Y, legacyUp.Y, 4);
        Assert.Equal(evilUp.Z, legacyUp.Z, 4);
        Assert.Equal(evilLeft.X, legacyLeft.X, 4);
        Assert.Equal(evilLeft.Y, legacyLeft.Y, 4);
        Assert.Equal(evilLeft.Z, legacyLeft.Z, 4);
    }

    [Fact]
    public void EvilHopAssetTransformAdapter_VolumeBoxPositionSetter_TranslatesBoundsPreservingDimensions()
    {
        var voluHost = CreateEvilHopHost(AssetType.Volume, 0x60000002u, "EVIL_VOLU_BOX_MOVE");
        var volu = (VolumeAsset)voluHost.EvilHopAsset;
        var box = new VolumeAsset.Bound.Box
        {
            Lower = new NumVector3(-2f, -1f, 0f),
            Upper = new NumVector3(4f, 3f, 6f)
        };
        volu.Shape = box;

        var adapter = DefaultAssetTransformAdapterFactory.Instance.CreateTransformAdapter(voluHost);
        Assert.NotNull(adapter);
        Assert.Equal(new Vector3(1f, 1f, 3f), adapter.Position);

        NumVector3 originalSize = box.Upper - box.Lower;
        adapter.Position = new Vector3(10f, -5f, 8f);

        Assert.Equal(new Vector3(10f, -5f, 8f), adapter.Position);
        Assert.Equal(new NumVector3(7f, -7f, 5f), box.Lower);
        Assert.Equal(new NumVector3(13f, -3f, 11f), box.Upper);
        Assert.Equal(originalSize, box.Upper - box.Lower);
    }

    [Fact]
    public void EvilHopAssetTransformAdapter_Scale_ClampsNegativeRadiiForSoundTriggerAndMovePoint()
    {
        var factory = DefaultAssetTransformAdapterFactory.Instance;

        // 1. SoundFXAsset: InnerRadius clamps to 0f and OuterRadius uses applied delta and clamps to >= 0f
        var sfxHost = CreateEvilHopHost(AssetType.SoundFX, 0x60000003u, "EVIL_SFX_CLAMP");
        var sfx = (SoundFXAsset)sfxHost.EvilHopAsset;
        sfx.Positional = true;
        sfx.InnerRadius = 2f;
        sfx.OuterRadius = 5f;
        var sfxAdapter = factory.CreateTransformAdapter(sfxHost);
        Assert.NotNull(sfxAdapter);

        sfxAdapter.Scale = new Vector3(-4f, 2f, 2f);
        Assert.Equal(0f, sfx.InnerRadius, 4);
        Assert.Equal(3f, sfx.OuterRadius, 4);

        // When OuterRadius < InnerRadius initially, OuterRadius also clamps at 0f
        sfx.InnerRadius = 5f;
        sfx.OuterRadius = 2f;
        sfxAdapter.Scale = new Vector3(-1f, 5f, 5f);
        Assert.Equal(0f, sfx.InnerRadius, 4);
        Assert.Equal(0f, sfx.OuterRadius, 4);

        // 2. TriggerAsset (Sphere): radius clamps to >= 0f
        var sphereTrigHost = CreateEvilHopHost(AssetType.Trigger, 0x60000004u, "EVIL_TRIG_SPHERE_CLAMP");
        var sphereTrig = (TriggerAsset)sphereTrigHost.EvilHopAsset;
        sphereTrig.Kind = TriggerAsset.Shape.Sphere;
        sphereTrig.TriggerPosition1 = new NumVector3(3f, 0f, 0f);
        var sphereAdapter = factory.CreateTransformAdapter(sphereTrigHost);
        Assert.NotNull(sphereAdapter);

        sphereAdapter.Scale = new Vector3(-2f, 3f, 3f);
        Assert.Equal(0f, sphereTrig.TriggerPosition1.X, 4);

        // 3. TriggerAsset (Cylinder): radius and height clamp to >= 0f
        var cylTrigHost = CreateEvilHopHost(AssetType.Trigger, 0x60000005u, "EVIL_TRIG_CYL_CLAMP");
        var cylTrig = (TriggerAsset)cylTrigHost.EvilHopAsset;
        cylTrig.Kind = TriggerAsset.Shape.Cylinder;
        cylTrig.TriggerPosition1 = new NumVector3(3f, 4f, 0f);
        var cylAdapter = factory.CreateTransformAdapter(cylTrigHost);
        Assert.NotNull(cylAdapter);

        cylAdapter.Scale = new Vector3(-2f, -5f, 3f);
        Assert.Equal(0f, cylTrig.TriggerPosition1.X, 4);
        Assert.Equal(0f, cylTrig.TriggerPosition1.Y, 4);

        // 4. MovePointAsset: ArenaRadius clamps to small positive floor (0.001f) and stays scalable
        bool previousDrawAllAsPoints = AssetMVPT.DrawAllAsPoints;
        try
        {
            AssetMVPT.DrawAllAsPoints = false;
            var mvptHost = CreateEvilHopHost(AssetType.MovePoint, 0x60000006u, "EVIL_MVPT_CLAMP");
            var mvpt = (MovePointAsset)mvptHost.EvilHopAsset;
            mvpt.ArenaRadius = 3f;
            var mvptAdapter = factory.CreateTransformAdapter(mvptHost);
            Assert.NotNull(mvptAdapter);
            Assert.True(mvptAdapter.CanScale);

            mvptAdapter.Scale = new Vector3(-5f, 3f, 3f);
            Assert.Equal(0.001f, mvpt.ArenaRadius, 5);
            Assert.True(mvptAdapter.CanScale);
        }
        finally
        {
            AssetMVPT.DrawAllAsPoints = previousDrawAllAsPoints;
        }
    }

    [Fact]
    public void EvilHopAssetTransformAdapter_MovePointCanScale_ReflectsArenaRadiusAndDrawAllAsPoints()
    {
        bool previousDrawAllAsPoints = AssetMVPT.DrawAllAsPoints;
        try
        {
            var mvptHost = CreateEvilHopHost(AssetType.MovePoint, 0x60000007u, "EVIL_MVPT_CANSCALE");
            var mvpt = (MovePointAsset)mvptHost.EvilHopAsset;
            var adapter = DefaultAssetTransformAdapterFactory.Instance.CreateTransformAdapter(mvptHost);
            Assert.NotNull(adapter);

            AssetMVPT.DrawAllAsPoints = false;
            mvpt.ArenaRadius = 2.5f;
            Assert.True(adapter.CanScale);

            mvpt.ArenaRadius = 0f;
            Assert.False(adapter.CanScale);

            mvpt.ArenaRadius = -1f;
            Assert.False(adapter.CanScale);

            mvpt.ArenaRadius = 2.5f;
            AssetMVPT.DrawAllAsPoints = true;
            Assert.False(adapter.CanScale);
        }
        finally
        {
            AssetMVPT.DrawAllAsPoints = previousDrawAllAsPoints;
        }
    }
}
