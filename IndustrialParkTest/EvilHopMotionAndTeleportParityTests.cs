using EvilHop.Assets;
using EvilHop.Common;
using EvilHop.Primitives;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Gizmos;
using RenderWareFile;
using SharpDX;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Runtime.CompilerServices;
using Xunit;
using EvilLink = EvilHop.Assets.Link;
using LegacyAsset = IndustrialPark.Assets.Asset;
using LegacyLink = IndustrialPark.Assets.Link;
using NumVector3 = System.Numerics.Vector3;
using Vector3 = SharpDX.Vector3;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public sealed class EvilHopMotionAndTeleportParityTests
{
    private sealed class ActionDisposable(Action onDispose) : IDisposable
    {
        public void Dispose() => onDispose();
    }

    private sealed class StubArchiveContext : IArchiveContext
    {
        private readonly Dictionary<uint, AssetHost> hosts = [];

        public StubArchiveContext(params AssetHost[] initialHosts)
        {
            foreach (var host in initialHosts)
                hosts[host.AssetID] = host;
        }

        public bool AssetExists(uint assetID) => hosts.ContainsKey(assetID);
        public bool ContainsAssetInOpenArchives(uint assetID) => hosts.ContainsKey(assetID);

        public bool TryGetAsset(uint assetID, out LegacyAsset asset)
        {
            if (hosts.TryGetValue(assetID, out var host) && !host.IsEvilHopBacked && host.LegacyAsset != null)
            {
                asset = host.LegacyAsset;
                return true;
            }

            asset = null;
            return false;
        }

        public bool TryGetAsset<T>(uint assetID, out T asset) where T : LegacyAsset
        {
            if (TryGetAsset(assetID, out var found) && found is T typed)
            {
                asset = typed;
                return true;
            }

            asset = null;
            return false;
        }

        public bool TryGetHost(uint assetID, out AssetHost host) => hosts.TryGetValue(assetID, out host);

        public string GetAssetName(uint assetID) =>
            hosts.TryGetValue(assetID, out var host) ? host.AssetName : $"0x{assetID:X8}";

        public IEnumerable<LegacyAsset> EnumerateAssets()
        {
            foreach (var host in hosts.Values)
            {
                if (!host.IsEvilHopBacked && host.LegacyAsset != null)
                    yield return host.LegacyAsset;
            }
        }

        public IEnumerable<AssetHost> EnumerateHosts() => hosts.Values;
    }

    private sealed class HeadlessRenderContext : IRenderContext
    {
        public SharpDevice Device { get; set; }
        public ShaderResourceView WhiteDefault { get; set; }
        public ITextureProvider TextureProvider { get; set; }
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

        public List<IAssetRenderAdapter> CalculatedAdapters { get; } = [];
        public List<uint> CalculatedAssetIds { get; } = [];
        public List<AssetHost> CalculatedHosts { get; } = [];

        public void CalculateTransformation(IRenderableAsset asset) { }

        public void CalculateTransformation(IAssetRenderAdapter adapter)
        {
            CalculatedAdapters.Add(adapter);
            adapter.CalculateTransformation(null);
        }

        public void CalculateTransformation(uint assetID) => CalculatedAssetIds.Add(assetID);

        public void CalculateTransformation(AssetHost host)
        {
            if (host == null)
                return;

            CalculatedHosts.Add(host);
            CalculatedAssetIds.Add(host.AssetID);
        }

        public void CalculateTransformation(LegacyAsset asset) { }
        public void SetupAsset(ISetupableAsset asset) { }
        public void SetupAsset(Action<SharpRenderer> action) { }
    }

    private sealed class RecordingRenderInvalidator : IAssetRenderInvalidator
    {
        public List<LegacyAsset> RecalculatedAssets { get; } = [];
        public List<uint> RecalculatedAssetIds { get; } = [];

        public void SetupAsset(LegacyAsset asset) { }
        public void RecalculateTransformation(LegacyAsset asset) => RecalculatedAssets.Add(asset);
        public void RecalculateTransformation(uint assetID) => RecalculatedAssetIds.Add(assetID);
    }

    private static IDisposable UseMovementPreview(bool enabled)
    {
        bool previous = EntityRenderAdapter.MovementPreview;
        EntityRenderAdapter.MovementPreview = enabled;
        return new ActionDisposable(() => EntityRenderAdapter.MovementPreview = previous);
    }

    private static void AssertMatrixClose(Matrix expected, Matrix actual, float epsilon = 1e-4f)
    {
        Assert.Equal(expected.M11, actual.M11, epsilon);
        Assert.Equal(expected.M12, actual.M12, epsilon);
        Assert.Equal(expected.M13, actual.M13, epsilon);
        Assert.Equal(expected.M14, actual.M14, epsilon);
        Assert.Equal(expected.M21, actual.M21, epsilon);
        Assert.Equal(expected.M22, actual.M22, epsilon);
        Assert.Equal(expected.M23, actual.M23, epsilon);
        Assert.Equal(expected.M24, actual.M24, epsilon);
        Assert.Equal(expected.M31, actual.M31, epsilon);
        Assert.Equal(expected.M32, actual.M32, epsilon);
        Assert.Equal(expected.M33, actual.M33, epsilon);
        Assert.Equal(expected.M34, actual.M34, epsilon);
        Assert.Equal(expected.M41, actual.M41, epsilon);
        Assert.Equal(expected.M42, actual.M42, epsilon);
        Assert.Equal(expected.M43, actual.M43, epsilon);
        Assert.Equal(expected.M44, actual.M44, epsilon);
    }

    private static Archive CreateHeadlessArchive()
    {
        var archive = new Archive(
            Platform.GameCube,
            GameVersion.BFBB,
            DateTime.UnixEpoch,
            "TEST",
            autoLayers: true,
            addDefaultAssets: false,
            subscriptions: true,
            host: HeadlessArchiveHost.Instance);
        archive.AddLayer(LayerType.Default);
        return archive;
    }

    private static SharpRenderer CreateHeadlessRendererWithCamera(Vector3 cameraPosition, AssetRenderer assetRenderer = null)
    {
        var renderer = (SharpRenderer)RuntimeHelpers.GetUninitializedObject(typeof(SharpRenderer));
        var camera = new SharpCamera();
        camera.SetPosition(cameraPosition);
        renderer.Camera = camera;
        renderer.Assets = assetRenderer;
        return renderer;
    }

    private static AssetHost CreateEvilHopPlatform(uint id, Vector3 pos, Vector3 scale, float yawDeg, float pitchDeg, float rollDeg, PlatformType platType, EvilHop.Assets.Motion motion)
    {
        var plat = new PlatformAsset
        {
            Id = new AssetId(id),
            Name = $"EVIL_PLAT_{id:X}",
            Position = new NumVector3(pos.X, pos.Y, pos.Z),
            Scale = new NumVector3(scale.X, scale.Y, scale.Z),
            Angle = new NumVector3(
                MathUtil.DegreesToRadians(yawDeg),
                MathUtil.DegreesToRadians(pitchDeg),
                MathUtil.DegreesToRadians(rollDeg)),
            Motion = motion
        };
        plat.Physical.PlatformType = platType;
        return AssetHost.FromEvilHop(plat, GameVersion.BFBB, Platform.GameCube);
    }

    [Fact]
    public void ExtendRetract_EvilHopPlatform_AdvancesAndResetsMovementPreview()
    {
        var pos = new Vector3(10f, 5f, -3f);
        var scale = new Vector3(1.5f, 2f, 0.75f);

        var evilMotion = new EntityMotion.ExtendRetract
        {
            RetractPosition = new NumVector3(pos.X, pos.Y, pos.Z),
            ExtendOffset = new NumVector3(12f, -4f, 8f),
            ExtendTime = 1.0f,
            ExtendWaitTime = 0.5f,
            RetractTime = 0.75f,
            RetractWaitTime = 0.25f
        };

        var evilHost = CreateEvilHopPlatform(0x1002, pos, scale, 30f, -15f, 45f, PlatformType.ExtendRetract, evilMotion);
        var evilAdapter = new EvilHopPlatEntityRenderAdapter(evilHost, (PlatformAsset)evilHost.EvilHopAsset, null, new StubArchiveContext());
        evilAdapter.CalculateTransformation(null);
        Matrix restWorld = evilAdapter.World;

        using (UseMovementPreview(true))
        {
            evilAdapter.UpdateMovementPreview(16.0);
            _ = evilAdapter.LocalWorld(null);
            evilAdapter.UpdateMovementPreview(30.0);
            Matrix midWorld = evilAdapter.LocalWorld(null);
            Assert.NotEqual(restWorld, midWorld);

            evilAdapter.ResetMovementPreview();
            evilAdapter.UpdateMovementPreview(1.0);
            AssertMatrixClose(restWorld, evilAdapter.LocalWorld(null), 1e-2f);
        }
    }

    [Fact]
    public void Orbit_EvilHopPlatform_AdvancesAlongEllipticalPath()
    {
        var pos = new Vector3(2f, -1f, 7f);
        var scale = new Vector3(1f, 1.5f, 1f);

        var evilMotion = new EntityMotion.Orbit
        {
            Width = 6f,
            Height = 3.5f,
            Period = 2.0f
        };

        var evilHost = CreateEvilHopPlatform(0x2002, pos, scale, 0f, 0f, 0f, PlatformType.Orbit, evilMotion);
        var evilAdapter = new EvilHopPlatEntityRenderAdapter(evilHost, (PlatformAsset)evilHost.EvilHopAsset, null, new StubArchiveContext());
        evilAdapter.CalculateTransformation(null);

        using (UseMovementPreview(true))
        {
            evilAdapter.UpdateMovementPreview(1.0);
            Vector3 startPos = evilAdapter.LocalWorld(null).TranslationVector;
            evilAdapter.UpdateMovementPreview(30.0);
            Vector3 quarterPos = evilAdapter.LocalWorld(null).TranslationVector;
            Assert.NotEqual(startPos, quarterPos);
        }
    }

    [Fact]
    public void MovePoint_EvilHopPlatform_ResolvesEvilHopMovePointChain()
    {
        var mvpt1 = new MovePointAsset
        {
            Id = new AssetId(0x3001),
            Name = "EVIL_MVPT_1",
            Position = new NumVector3(0f, 0f, 0f),
            Delay = 0.25f,
            SiblingIds = { new AssetId(0x3002) }
        };
        var mvpt2 = new MovePointAsset
        {
            Id = new AssetId(0x3002),
            Name = "EVIL_MVPT_2",
            Position = new NumVector3(10f, 0f, 0f),
            Delay = 0.25f,
            SiblingIds = { new AssetId(0x3001) }
        };
        var context = new StubArchiveContext(
            AssetHost.FromEvilHop(mvpt1, GameVersion.BFBB, Platform.GameCube),
            AssetHost.FromEvilHop(mvpt2, GameVersion.BFBB, Platform.GameCube));

        var evilMotion = new EntityMotion.MovePoint
        {
            MovePointId = new AssetId(0x3001),
            Speed = 5f
        };
        var evilHost = CreateEvilHopPlatform(0x3010, Vector3.Zero, Vector3.One, 0f, 0f, 0f, PlatformType.MovePoint, evilMotion);
        var evilAdapter = new EvilHopPlatEntityRenderAdapter(evilHost, (PlatformAsset)evilHost.EvilHopAsset, null, context);
        evilAdapter.CalculateTransformation(null);

        using (UseMovementPreview(true))
        {
            evilAdapter.UpdateMovementPreview(1.0);
            Vector3 p0 = evilAdapter.LocalWorld(null).TranslationVector;
            for (int i = 0; i < 60; i++)
            {
                evilAdapter.UpdateMovementPreview(1.0);
                _ = evilAdapter.LocalWorld(null);
            }
            Vector3 p1 = evilAdapter.LocalWorld(null).TranslationVector;
            Assert.True(p1.X > p0.X);
        }
    }

    [Theory]
    [InlineData(EMovementType.Slide, EMechanismFlags.ReturnToStart)]
    [InlineData(EMovementType.Rotate, EMechanismFlags.DontLoop)]
    [InlineData(EMovementType.SlideAndRotate, EMechanismFlags.ReturnToStart)]
    public void Mechanism_EvilHopPlatform_EvaluatesSlideAndRotate(EMovementType movementType, EMechanismFlags loopMode)
    {
        var evilMotion = new EntityMotion.Mechanism
        {
            Movement = (EntityMotion.Mechanism.Sequence)movementType,
            Loop = (EntityMotion.Mechanism.LoopBehavior)loopMode,
            SlideAxis = EntityMotion.Mechanism.Axis.X,
            SlideDistance = 8f,
            SlideTime = 1.0f,
            RotateAxis = EntityMotion.Mechanism.Axis.Y,
            RotateDistance = 90f,
            RotateTime = 1.0f
        };
        var evilHost = CreateEvilHopPlatform(0x4001, Vector3.Zero, Vector3.One, 0f, 0f, 0f, PlatformType.Mechanism, evilMotion);
        var evilAdapter = new EvilHopPlatEntityRenderAdapter(evilHost, (PlatformAsset)evilHost.EvilHopAsset, null, new StubArchiveContext());
        evilAdapter.CalculateTransformation(null);

        using (UseMovementPreview(true))
        {
            evilAdapter.UpdateMovementPreview(1.0);
            Matrix start = evilAdapter.LocalWorld(null);
            for (int i = 0; i < 30; i++)
                evilAdapter.UpdateMovementPreview(1.0);
            Matrix mid = evilAdapter.LocalWorld(null);
            Assert.NotEqual(start, mid);
        }
    }

    [Fact]
    public void Pendulum_EvilHopPlatform_SwingsAlongArc()
    {
        var evilMotion = new EntityMotion.Pendulum
        {
            Length = 5f,
            Range = MathUtil.DegreesToRadians(45f),
            Period = 2.0f
        };
        var evilHost = CreateEvilHopPlatform(0x5001, new Vector3(0f, 10f, 0f), Vector3.One, 0f, 0f, 0f, PlatformType.Pendulum, evilMotion);
        var evilAdapter = new EvilHopPlatEntityRenderAdapter(evilHost, (PlatformAsset)evilHost.EvilHopAsset, null, new StubArchiveContext());
        evilAdapter.CalculateTransformation(null);

        using (UseMovementPreview(true))
        {
            evilAdapter.UpdateMovementPreview(1.0);
            Matrix start = evilAdapter.LocalWorld(null);
            evilAdapter.UpdateMovementPreview(30.0);
            Matrix mid = evilAdapter.LocalWorld(null);
            Assert.NotEqual(start, mid);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SkydomeTracking_EvilHopPlatform_TracksCameraAxes(bool useY)
    {
        var evilHost = CreateEvilHopPlatform(0x6001, new Vector3(0f, 5f, 0f), Vector3.One, 0f, 0f, 0f, PlatformType.Mechanism, new EntityMotion.Mechanism());
        var plat = (PlatformAsset)evilHost.EvilHopAsset;
        plat.Links.Add(new EvilLink
        {
            DestinationEvent = (short)BFBBEvent.SetSkyDome,
            DestinationAssetId = new AssetId(0x6001),
            Params = ImmutableArray.Create<Parameter>(
                new FloatParameter(0f),
                new FloatParameter(useY ? 1f : 0f),
                new FloatParameter(0f),
                new FloatParameter(0f))
        });

        var evilAdapter = new EvilHopPlatEntityRenderAdapter(evilHost, plat, null, new StubArchiveContext());
        evilAdapter.CalculateTransformation(null);

        var renderer = CreateHeadlessRendererWithCamera(new Vector3(12f, 34f, 56f));
        using (UseMovementPreview(true))
        {
            Vector3 worldPos = evilAdapter.LocalWorld(renderer).TranslationVector;
            Assert.Equal(12f, worldPos.X, 1e-3f);
            Assert.Equal(useY ? 34f : 5f, worldPos.Y, 1e-3f);
            Assert.Equal(56f, worldPos.Z, 1e-3f);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DrivenEntity_InheritsEvilHopPlatformMotion(bool useRotation)
    {
        var driverMotion = new EntityMotion.Mechanism
        {
            Movement = EntityMotion.Mechanism.Sequence.SlideAndRotate,
            Loop = EntityMotion.Mechanism.LoopBehavior.ReturnToStart,
            SlideAxis = EntityMotion.Mechanism.Axis.X,
            SlideDistance = 6f,
            SlideTime = 1.0f,
            RotateAxis = EntityMotion.Mechanism.Axis.Y,
            RotateDistance = 90f,
            RotateTime = 1.0f
        };
        var driverHost = CreateEvilHopPlatform(0x7001, new Vector3(10f, 0f, 0f), Vector3.One, 0f, 0f, 0f, PlatformType.Mechanism, driverMotion);
        var child = new SimpleObjectAsset
        {
            Id = new AssetId(0x7002),
            Name = "DRIVEN_SIMP",
            Position = new NumVector3(12f, 3f, 0f),
            Scale = NumVector3.One
        };
        child.Links.Add(new EvilLink
        {
            DestinationEvent = (short)BFBBEvent.Drivenby,
            DestinationAssetId = new AssetId(0x7001),
            Params = ImmutableArray.Create<Parameter>(
                new FloatParameter(useRotation ? 1f : 0f),
                new FloatParameter(0f),
                new FloatParameter(0f),
                new FloatParameter(0f))
        });
        var childHost = AssetHost.FromEvilHop(child, GameVersion.BFBB, Platform.GameCube);

        var assetRenderer = new AssetRenderer { PauseMatrixRecalculation = true };
        var context = new StubArchiveContext(driverHost, childHost);
        var driverAdapter = new EvilHopPlatEntityRenderAdapter(driverHost, (PlatformAsset)driverHost.EvilHopAsset, assetRenderer, context);
        var childAdapter = new EvilHopEntityRenderAdapter(childHost, child, assetRenderer, context);
        driverAdapter.CalculateTransformation(null);
        childAdapter.CalculateTransformation(null);
        assetRenderer.AddRenderAdapter(driverAdapter);
        assetRenderer.AddRenderAdapter(childAdapter);

        var renderer = CreateHeadlessRendererWithCamera(Vector3.Zero, assetRenderer);
        using (UseMovementPreview(true))
        {
            driverAdapter.UpdateMovementPreview(1.0);
            childAdapter.UpdateMovementPreview(1.0);
            Matrix start = childAdapter.LocalWorld(renderer);
            for (int i = 0; i < 30; i++)
            {
                driverAdapter.UpdateMovementPreview(1.0);
                childAdapter.UpdateMovementPreview(1.0);
            }
            Matrix moved = childAdapter.LocalWorld(renderer);
            Assert.NotEqual(start, moved);
        }
    }

    [Fact]
    public void Duplicator_MovePointOrbitPreview_AdvancesWithMovementPreview()
    {
        var mvpt = new MovePointAsset
        {
            Id = new AssetId(0x7501),
            Name = "DUPC_MVPT",
            Position = new NumVector3(10f, 2f, -4f),
            ZoneRadius = 3f
        };
        var context = new StubArchiveContext(AssetHost.FromEvilHop(mvpt, GameVersion.BFBB, Platform.GameCube));
        var dupc = new DuplicatorAsset
        {
            Id = new AssetId(0x7502),
            Name = "TEST_DUPC"
        };
        dupc.Template.Position = new NumVector3(10f, 2f, -4f);
        dupc.Template.Scale = NumVector3.One;
        dupc.Template.MovePointId = new AssetId(0x7501);
        var dupcHost = AssetHost.FromEvilHop(dupc, GameVersion.BFBB, Platform.GameCube);
        var adapter = Assert.IsType<EvilHopDupcRenderAdapter>(
            DefaultAssetAdapterFactory.Instance.CreateRenderAdapter(dupcHost, null, context));
        adapter.CalculateTransformation(null);

        using (UseMovementPreview(true))
        {
            adapter.UpdateMovementPreview(1.0);
            Matrix start = adapter.LocalWorld();
            adapter.UpdateMovementPreview(45.0);
            Matrix moved = adapter.LocalWorld();
            Assert.NotEqual(start, moved);
        }
    }

    [Fact]
    public void TeleportDynamicAsset_TransformAdapter_ReadsWritesHidesAndInvalidatesEvilHopMarker()
    {
        var archive = CreateHeadlessArchive();
        var renderContext = new HeadlessRenderContext();
        var assetRenderer = new AssetRenderer(renderContext);
        assetRenderer.RegisterSubscriptions(archive);

        const uint markerId = 0x8001;
        const uint teleportId = 0x8002;

        var marker = new MarkerAsset
        {
            Id = new AssetId(markerId),
            Name = "TP_MRKR",
            Position = new NumVector3(1f, 2f, 3f)
        };
        var markerHost = AssetHost.FromEvilHop(marker, GameVersion.BFBB, Platform.GameCube);

        var teleport = new TeleportDynamicAsset
        {
            Id = new AssetId(teleportId),
            Name = "TP_DYNA",
            MarkerId = new AssetId(markerId)
        };
        var teleportHost = AssetHost.FromEvilHop(teleport, GameVersion.BFBB, Platform.GameCube);

        archive.AddNewAssetHost(markerHost, 0);
        archive.AddNewAssetHost(teleportHost, 0);

        var transformAdapter = EvilHopAssetTransformAdapter.Create(teleportHost);
        Assert.NotNull(transformAdapter);
        Assert.True(transformAdapter.CanMove);
        Assert.False(transformAdapter.CanRotate);
        Assert.False(transformAdapter.CanScale);
        Assert.Equal(new Vector3(1f, 2f, 3f), transformAdapter.Position);

        renderContext.CalculatedAdapters.Clear();
        Assert.False(markerHost.IsInvisible);

        int markerNotifyCount = 0;
        markerHost.AssetPropertyChanged += _ => markerNotifyCount++;

        transformAdapter.Position = new Vector3(12f, 34f, 56f);

        Assert.Equal(new NumVector3(12f, 34f, 56f), marker.Position);
        Assert.Equal(new Vector3(12f, 34f, 56f), transformAdapter.Position);
        Assert.True(markerHost.IsInvisible);
        Assert.Equal(0, markerNotifyCount);
        Assert.DoesNotContain(renderContext.CalculatedAdapters, a => a.AssetID == markerId);

        // Recalculation and notification occur on commit rather than per drag frame.
        markerHost.NotifyAssetChanged(hard: false);
        Assert.Equal(1, markerNotifyCount);
        Assert.Contains(renderContext.CalculatedAdapters, a => a.AssetID == markerId);
    }

    private sealed class RecordingArchiveSession : IArchiveSession
    {
        public List<AssetHost> ArchiveHosts { get; } = [];
        public List<AssetHost> SelectedHostList { get; } = [];
        public int BeginTransactionCount { get; private set; }
        public int EndTransactionCount { get; private set; }
        public List<(IReadOnlyList<AssetHost> Hosts, bool Hard)> HostCommits { get; } = [];

        public bool HasArchive => true;
        public string CurrentFilePath => "test.hip";
        public string LevelName => "TEST";
        public GameVersion Game => GameVersion.BFBB;
        public Platform Platform => Platform.GameCube;
        public bool AutoLayers => true;
        public bool UnsavedChanges { get; set; }
        public bool Targeted => true;
        public bool HasSelectedAssets => SelectedHostList.Count > 0;
        public int SelectedLayerIndex { get; set; }
        public IEnumerable<LegacyAsset> Assets => SelectedHostList.Where(h => h.LegacyAsset != null).Select(h => h.LegacyAsset);
        public IEnumerable<AssetHost> Hosts => SelectedHostList;
        public IEnumerable<AssetType> AssetTypes => [];
        public IEnumerable<LegacyAsset> SelectedAssets => Assets;
        public IEnumerable<AssetHost> SelectedHosts => SelectedHostList;
        public IEnumerable<uint> SelectedAssetIDs => SelectedHostList.Select(h => h.AssetID);

        public bool ContainsAsset(uint assetID) => true;
        public bool ContainsAsset(LegacyAsset asset) => asset != null;
        public bool IsSameArchive(Archive other) => false;

        public void BeginTransaction() => BeginTransactionCount++;
        public void EndTransaction() => EndTransactionCount++;
        public IDisposable BeginTransactionScope() => new ActionDisposable(() => { });
        public void CommitAssetPropertyChanges(IEnumerable<LegacyAsset> assets, bool hard) { }

        public void CommitAssetPropertyChanges(IEnumerable<AssetHost> hosts, bool hard)
        {
            HostCommits.Add((hosts.ToList(), hard));
            UnsavedChanges = true;
        }

        public void CollectReferencedTransformHosts(
            IReadOnlySet<uint> movedAssetIDs,
            IReadOnlySet<uint> movedMarkerIDs,
            ICollection<AssetHost> destination)
        {
            GizmoTransformMath.CollectReferencedTransformHosts(ArchiveHosts, movedAssetIDs, movedMarkerIDs, destination);
        }

        public void HideAssets(IEnumerable<uint> assetIDs) { }
        public void CloseArchiveEditor() { }
    }

    [Fact]
    public void TeleportDynamicAsset_GizmoDragSession_DefersNotificationsAndCommitsMarkerInSingleTransaction()
    {
        var archive = CreateHeadlessArchive();
        var renderContext = new HeadlessRenderContext();

        const uint markerId = 0x8201;
        const uint teleportId = 0x8202;
        const uint zeroMarkerTeleportId = 0x8203;
        const uint missingMarkerTeleportId = 0x8204;

        var marker = new MarkerAsset
        {
            Id = new AssetId(markerId),
            Name = "DRAG_TP_MRKR",
            Position = new NumVector3(1f, 2f, 3f)
        };
        var markerHost = AssetHost.FromEvilHop(marker, GameVersion.BFBB, Platform.GameCube);

        var teleport = new TeleportDynamicAsset
        {
            Id = new AssetId(teleportId),
            Name = "DRAG_TP_DYNA",
            MarkerId = new AssetId(markerId)
        };
        var teleportHost = AssetHost.FromEvilHop(teleport, GameVersion.BFBB, Platform.GameCube);

        var zeroMarkerTeleport = new TeleportDynamicAsset
        {
            Id = new AssetId(zeroMarkerTeleportId),
            Name = "ZERO_MRKR_TP",
            MarkerId = new AssetId(0u)
        };
        var zeroMarkerTeleportHost = AssetHost.FromEvilHop(zeroMarkerTeleport, GameVersion.BFBB, Platform.GameCube);

        var missingMarkerTeleport = new TeleportDynamicAsset
        {
            Id = new AssetId(missingMarkerTeleportId),
            Name = "MISSING_MRKR_TP",
            MarkerId = new AssetId(0x99999999u)
        };
        var missingMarkerTeleportHost = AssetHost.FromEvilHop(missingMarkerTeleport, GameVersion.BFBB, Platform.GameCube);

        archive.AddNewAssetHost(markerHost, 0);
        archive.AddNewAssetHost(teleportHost, 0);
        archive.AddNewAssetHost(zeroMarkerTeleportHost, 0);
        archive.AddNewAssetHost(missingMarkerTeleportHost, 0);

        Assert.True(EvilHopHostLookups.TryGetMarkerHost(teleportHost, markerId, out AssetHost resolvedMarkerHost));
        Assert.Same(markerHost, resolvedMarkerHost);
        Assert.False(EvilHopHostLookups.TryGetMarkerHost(zeroMarkerTeleportHost, 0u, out _));
        Assert.False(EvilHopHostLookups.TryGetMarkerHost(missingMarkerTeleportHost, 0x99999999u, out _));

        // 1. Dragging a TeleportDynamicAsset with a valid marker: no per-frame undo notifications, single commit with both hosts
        int markerNotifications = 0;
        markerHost.AssetPropertyChanged += _ => markerNotifications++;

        var placement = new GizmoPlacementCalculator();
        placement.RefreshSelectedHosts([teleportHost]);
        var gizmos = placement.UpdateActiveGizmos(GizmoMode.Position, new Vector3(1f, 2f, -10f), out _);
        Assert.NotNull(gizmos);

        var session = new RecordingArchiveSession();
        session.SelectedHostList.Add(teleportHost);

        var dragSession = new GizmoDragSession();
        dragSession.Begin(GizmoMode.Position, gizmos[0], placement, null, () => [session]);

        var adapter = placement.SelectedMovableTargets[0];
        adapter.Position = new Vector3(5f, 6f, 7f);
        dragSession.MarkMovementApplied();
        adapter.Position = new Vector3(8f, 9f, 10f);
        dragSession.MarkMovementApplied();

        Assert.Equal(0, markerNotifications);

        dragSession.Finish(renderContext, () => [session]);

        Assert.Equal(1, session.BeginTransactionCount);
        Assert.Equal(1, session.EndTransactionCount);
        Assert.Single(session.HostCommits);
        Assert.Equal(2, session.HostCommits[0].Hosts.Count);
        Assert.Contains(teleportHost, session.HostCommits[0].Hosts);
        Assert.Contains(markerHost, session.HostCommits[0].Hosts);

        // 2. Unlinked TeleportDynamicAsset hosts (zero or missing MarkerId) report CanMove == false and produce null gizmos
        var placementInvalid = new GizmoPlacementCalculator();
        placementInvalid.RefreshSelectedHosts([zeroMarkerTeleportHost, missingMarkerTeleportHost]);
        Assert.Empty(placementInvalid.SelectedMovableTargets);
        Assert.Null(placementInvalid.UpdateActiveGizmos(GizmoMode.Position, new Vector3(0f, 0f, -10f), out _));
        Assert.Null(placementInvalid.UpdateActiveGizmos(GizmoMode.PositionLocal, new Vector3(0f, 0f, -10f), out _));
        Assert.Null(placementInvalid.UpdateActiveGizmos(GizmoMode.Rotation, new Vector3(0f, 0f, -10f), out _));
        Assert.Null(placementInvalid.UpdateActiveGizmos(GizmoMode.Scale, new Vector3(0f, 0f, -10f), out _));
    }

    [Fact]
    public void TryWriteMarkerPosition_EvilHopMarker_InvalidatesByHostIdWithZeroPropertyChangedNotifications()
    {
        var previousInvalidator = AssetServices.RenderInvalidator;
        var invalidator = new RecordingRenderInvalidator();
        AssetServices.RenderInvalidator = invalidator;

        try
        {
            const uint markerId = 0x8251;
            var marker = new MarkerAsset
            {
                Id = new AssetId(markerId),
                Name = "INVALIDATE_MRKR",
                Position = new NumVector3(1f, 2f, 3f)
            };
            var markerHost = AssetHost.FromEvilHop(marker, GameVersion.BFBB, Platform.GameCube);

            int notifyCount = 0;
            markerHost.AssetPropertyChanged += _ => notifyCount++;

            bool wrote = EvilHopHostLookups.TryWriteMarkerPosition(markerHost, new NumVector3(10f, 20f, 30f));

            Assert.True(wrote);
            Assert.Equal(new NumVector3(10f, 20f, 30f), marker.Position);
            Assert.True(markerHost.IsInvisible);
            Assert.Equal(0, notifyCount);
            Assert.Single(invalidator.RecalculatedAssetIds);
            Assert.Equal(markerId, invalidator.RecalculatedAssetIds[0]);
            Assert.Empty(invalidator.RecalculatedAssets);
        }
        finally
        {
            AssetServices.RenderInvalidator = previousInvalidator;
        }
    }

    [Fact]
    public void TeleportDynamicAsset_GizmoDragSession_RefreshesMarkerCoDependentTeleportAndAttachedSfxBeforeFinish()
    {
        var archive = CreateHeadlessArchive();
        var renderContext = new HeadlessRenderContext();

        const uint markerId = 0x8261;
        const uint teleportId = 0x8262;
        const uint coTeleportId = 0x8263;
        const uint attachedSfxId = 0x8264;

        var marker = new MarkerAsset
        {
            Id = new AssetId(markerId),
            Name = "LIVE_DRAG_MRKR",
            Position = new NumVector3(2f, 3f, 4f)
        };
        var markerHost = AssetHost.FromEvilHop(marker, GameVersion.BFBB, Platform.GameCube);

        var teleport = new TeleportDynamicAsset
        {
            Id = new AssetId(teleportId),
            Name = "LIVE_DRAG_TP_1",
            MarkerId = new AssetId(markerId)
        };
        var teleportHost = AssetHost.FromEvilHop(teleport, GameVersion.BFBB, Platform.GameCube);

        var coTeleport = new TeleportDynamicAsset
        {
            Id = new AssetId(coTeleportId),
            Name = "LIVE_DRAG_TP_2",
            MarkerId = new AssetId(markerId)
        };
        var coTeleportHost = AssetHost.FromEvilHop(coTeleport, GameVersion.BFBB, Platform.GameCube);

        var attachedSfx = new SoundFXAsset
        {
            Id = new AssetId(attachedSfxId),
            Name = "LIVE_DRAG_SFX",
            Positional = true,
            PlayFromEntity = true,
            AttachId = new AssetId(markerId),
            Position = new NumVector3(0f, 0f, 0f)
        };
        var attachedSfxHost = AssetHost.FromEvilHop(attachedSfx, GameVersion.BFBB, Platform.GameCube);

        archive.AddNewAssetHost(markerHost, 0);
        archive.AddNewAssetHost(teleportHost, 0);
        archive.AddNewAssetHost(coTeleportHost, 0);
        archive.AddNewAssetHost(attachedSfxHost, 0);

        int markerNotifications = 0;
        markerHost.AssetPropertyChanged += _ => markerNotifications++;

        var placement = new GizmoPlacementCalculator();
        placement.RefreshSelectedHosts([teleportHost]);
        var gizmos = placement.UpdateActiveGizmos(GizmoMode.Position, new Vector3(2f, 3f, -10f), out _);
        Assert.NotNull(gizmos);

        var session = new RecordingArchiveSession();
        session.ArchiveHosts.AddRange([markerHost, teleportHost, coTeleportHost, attachedSfxHost]);
        session.SelectedHostList.Add(teleportHost);

        var dragSession = new GizmoDragSession();
        dragSession.Begin(GizmoMode.Position, gizmos[0], placement, null, () => [session]);

        Assert.Equal(1, dragSession.DragDependentHosts.Count(h => ReferenceEquals(h, markerHost)));
        Assert.Contains(coTeleportHost, dragSession.DragDependentHosts);
        Assert.Contains(attachedSfxHost, dragSession.DragDependentHosts);

        var adapter = placement.SelectedMovableTargets[0];
        adapter.Position = new Vector3(12f, 13f, 14f);
        dragSession.MarkMovementApplied();
        dragSession.RefreshDependentTransforms(renderContext);

        // Live drag must recalculate marker, co-dependent teleport, and attached SoundFXAsset before Finish.
        Assert.Contains(markerHost, renderContext.CalculatedHosts);
        Assert.Contains(coTeleportHost, renderContext.CalculatedHosts);
        Assert.Contains(attachedSfxHost, renderContext.CalculatedHosts);
        Assert.Equal(0, markerNotifications);

        dragSession.Finish(renderContext, () => [session]);

        Assert.Equal(1, session.BeginTransactionCount);
        Assert.Equal(1, session.EndTransactionCount);
        Assert.Single(session.HostCommits);
        Assert.Equal(2, session.HostCommits[0].Hosts.Count);
        Assert.Contains(teleportHost, session.HostCommits[0].Hosts);
        Assert.Contains(markerHost, session.HostCommits[0].Hosts);

        // Multi-selecting both teleports referencing the same marker must not duplicate markerHost in DragDependentHosts.
        var multiPlacement = new GizmoPlacementCalculator();
        multiPlacement.RefreshSelectedHosts([teleportHost, coTeleportHost]);
        var multiGizmos = multiPlacement.UpdateActiveGizmos(GizmoMode.Position, new Vector3(12f, 13f, -10f), out _);
        Assert.NotNull(multiGizmos);

        var multiDrag = new GizmoDragSession();
        multiDrag.Begin(GizmoMode.Position, multiGizmos[0], multiPlacement, null, () => [session]);
        Assert.Equal(1, multiDrag.DragDependentHosts.Count(h => ReferenceEquals(h, markerHost)));
    }

    [Fact]
    public void DuplicatorAsset_NullTemplate_HandledSafelyByHostLookupsAndTransformAdapter()
    {
        var dupc = new DuplicatorAsset
        {
            Id = new AssetId(0x8301),
            Name = "NULL_TEMPLATE_DUPC",
            Template = null
        };
        var dupcHost = AssetHost.FromEvilHop(dupc, GameVersion.BFBB, Platform.GameCube);

        Assert.False(EvilHopHostLookups.TryExtractWorldPosition(dupcHost, out _));

        var adapter = EvilHopAssetTransformAdapter.Create(dupcHost);
        Assert.NotNull(adapter);
        Assert.False(adapter.CanMove);
        Assert.False(adapter.CanRotate);
        Assert.False(adapter.CanScale);
        Assert.Equal(Vector3.Zero, adapter.Position);
        Assert.Equal(Vector3.Zero, adapter.RotationEulerDegrees);
        Assert.Equal(Vector3.One, adapter.Scale);

        var placement = new GizmoPlacementCalculator();
        placement.RefreshSelectedHosts([dupcHost]);
        Assert.Empty(placement.SelectedMovableTargets);
        Assert.Empty(placement.SelectedRotatableTargets);
        Assert.Empty(placement.SelectedScalableTargets);
        Assert.Null(placement.UpdateActiveGizmos(GizmoMode.Position, new Vector3(0f, 0f, -10f), out _));
        Assert.Null(placement.UpdateActiveGizmos(GizmoMode.PositionLocal, new Vector3(0f, 0f, -10f), out _));
        Assert.Null(placement.UpdateActiveGizmos(GizmoMode.Rotation, new Vector3(0f, 0f, -10f), out _));
        Assert.Null(placement.UpdateActiveGizmos(GizmoMode.Scale, new Vector3(0f, 0f, -10f), out _));

        // Setters must safely no-op without throwing NullReferenceException.
        adapter.Position = new Vector3(1f, 2f, 3f);
        adapter.RotationEulerDegrees = new Vector3(15f, 30f, 45f);
        adapter.Scale = new Vector3(2f, 3f, 4f);

        Assert.Equal(Vector3.Zero, adapter.Position);
        Assert.Equal(Vector3.Zero, adapter.RotationEulerDegrees);
        Assert.Equal(Vector3.One, adapter.Scale);
    }
}
