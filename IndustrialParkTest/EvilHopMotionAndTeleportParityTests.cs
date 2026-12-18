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

        public void NotifyFogBackgroundColorChanged(AssetFOG fog) { }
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

    private static AssetPLAT CreateLegacyPlatform(uint id, Vector3 pos, Vector3 scale, float yawDeg, float pitchDeg, float rollDeg, PlatType platType, IndustrialPark.Assets.Motion motion)
    {
        var plat = new AssetPLAT($"LEGACY_PLAT_{id:X}", pos, AssetTemplate.Null)
        {
            assetID = id,
            ScaleX = scale.X,
            ScaleY = scale.Y,
            ScaleZ = scale.Z,
            Yaw = yawDeg,
            Pitch = pitchDeg,
            Roll = rollDeg,
            PlatformType = platType,
            Motion = motion
        };
        plat.SetGame(GameVersion.BFBB);
        return plat;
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
    public void ExtendRetract_FrameByFrameParity_BetweenLegacyAndEvilHop()
    {
        var pos = new Vector3(10f, 5f, -3f);
        var scale = new Vector3(1.5f, 2f, 0.75f);

        var legacyMotion = new Motion_ExtendRetract(GameVersion.BFBB)
        {
            RetractPositionX = pos.X,
            RetractPositionY = pos.Y,
            RetractPositionZ = pos.Z,
            ExtendDeltaPositionX = 12f,
            ExtendDeltaPositionY = -4f,
            ExtendDeltaPositionZ = 8f,
            ExtendTime = 1.0f,
            ExtendWaitTime = 0.5f,
            RetractTime = 0.75f,
            RetractWaitTime = 0.25f
        };
        var legacyPlat = CreateLegacyPlatform(0x1001, pos, scale, 30f, 15f, -10f, PlatType.ExtendRetract, legacyMotion);

        var evilMotion = new EntityMotion.ExtendRetract
        {
            RetractPosition = new NumVector3(pos.X, pos.Y, pos.Z),
            ExtendOffset = new NumVector3(12f, -4f, 8f),
            ExtendTime = 1.0f,
            ExtendWaitTime = 0.5f,
            RetractTime = 0.75f,
            RetractWaitTime = 0.25f
        };
        var evilHost = CreateEvilHopPlatform(0x1002, pos, scale, 30f, 15f, -10f, PlatformType.ExtendRetract, evilMotion);

        var legacyAdapter = Assert.IsType<PlatEntityRenderAdapter>(EntityRenderAdapter.Create(legacyPlat));
        var evilAdapter = Assert.IsType<EvilHopPlatEntityRenderAdapter>(
            EvilHopEntityRenderAdapter.Create(evilHost, (PlatformAsset)evilHost.EvilHopAsset));

        legacyAdapter.CalculateTransformation(null);
        evilAdapter.CalculateTransformation(null);

        using var _ = UseMovementPreview(true);
        double[] steps = [1, 14, 15, 30, 30, 15, 20, 25, 25, 30, 20];
        foreach (double dt in steps)
        {
            legacyAdapter.UpdateMovementPreview(dt);
            evilAdapter.UpdateMovementPreview(dt);
            AssertMatrixClose(legacyAdapter.LocalWorld(), evilAdapter.LocalWorld());
        }
    }

    [Fact]
    public void Orbit_FrameByFrameParity_BetweenLegacyAndEvilHop()
    {
        var pos = new Vector3(-4f, 8f, 12f);
        var scale = new Vector3(1f, 1f, 1f);

        var legacyMotion = new Motion_Orbit(GameVersion.BFBB)
        {
            CenterX = pos.X,
            CenterY = pos.Y,
            CenterZ = pos.Z,
            Width = 6f,
            Height = 9f,
            Period = 2.0f
        };
        var legacyPlat = CreateLegacyPlatform(0x1101, pos, scale, 45f, 0f, 0f, PlatType.Orbit, legacyMotion);

        var evilMotion = new EntityMotion.Orbit
        {
            Center = new NumVector3(pos.X, pos.Y, pos.Z),
            Width = 6f,
            Height = 9f,
            Period = 2.0f
        };
        var evilHost = CreateEvilHopPlatform(0x1102, pos, scale, 45f, 0f, 0f, PlatformType.Orbit, evilMotion);

        var legacyAdapter = Assert.IsType<PlatEntityRenderAdapter>(EntityRenderAdapter.Create(legacyPlat));
        var evilAdapter = Assert.IsType<EvilHopPlatEntityRenderAdapter>(
            EvilHopEntityRenderAdapter.Create(evilHost, (PlatformAsset)evilHost.EvilHopAsset));

        legacyAdapter.CalculateTransformation(null);
        evilAdapter.CalculateTransformation(null);

        using var _ = UseMovementPreview(true);
        for (int i = 0; i < 12; i++)
        {
            legacyAdapter.UpdateMovementPreview(15.0);
            evilAdapter.UpdateMovementPreview(15.0);
            AssertMatrixClose(legacyAdapter.LocalWorld(), evilAdapter.LocalWorld());
        }
    }

    [Fact]
    public void MovePoint_FrameByFrameParity_AndMixedArchiveResolution()
    {
        // Build a 2-point loop using legacy AssetMVPTs and an identical loop using EvilHop MovePointAssets.
        const uint legacyMp1Id = 0x2001;
        const uint legacyMp2Id = 0x2002;
        const uint evilMp1Id = 0x2101;
        const uint evilMp2Id = 0x2102;

        var legacyMp1 = new AssetMVPT("L_MP1", new Vector3(0f, 2f, 0f), GameVersion.BFBB, AssetTemplate.MovePoint)
        {
            assetID = legacyMp1Id,
            Delay = 0.25f,
            NextMovePoints = [new AssetID(legacyMp2Id)]
        };
        var legacyMp2 = new AssetMVPT("L_MP2", new Vector3(10f, 2f, 0f), GameVersion.BFBB, AssetTemplate.MovePoint)
        {
            assetID = legacyMp2Id,
            Delay = 0.1f,
            NextMovePoints = [new AssetID(legacyMp1Id)]
        };

        var evilMp1 = new MovePointAsset
        {
            Id = new AssetId(evilMp1Id),
            Name = "E_MP1",
            Position = new NumVector3(0f, 2f, 0f),
            Delay = 0.25f
        };
        evilMp1.SiblingIds.Add(new AssetId(evilMp2Id));

        var evilMp2 = new MovePointAsset
        {
            Id = new AssetId(evilMp2Id),
            Name = "E_MP2",
            Position = new NumVector3(10f, 2f, 0f),
            Delay = 0.1f
        };
        evilMp2.SiblingIds.Add(new AssetId(evilMp1Id));

        var context = new StubArchiveContext(
            AssetHost.FromLegacy(legacyMp1, Platform.GameCube),
            AssetHost.FromLegacy(legacyMp2, Platform.GameCube),
            AssetHost.FromEvilHop(evilMp1, GameVersion.BFBB, Platform.GameCube),
            AssetHost.FromEvilHop(evilMp2, GameVersion.BFBB, Platform.GameCube));

        var pos = new Vector3(0f, 2f, 0f);
        var scale = Vector3.One;

        // 1. Legacy PLAT -> Legacy MVPT vs EvilHop Platform -> EvilHop MovePoint
        var legacyPlat = CreateLegacyPlatform(0x2201, pos, scale, 15f, 0f, 0f, PlatType.MovePoint,
            new Motion_MovePoint(GameVersion.BFBB, pos) { MovePoint = legacyMp1Id, Speed = 5f });
        var evilPlatHost = CreateEvilHopPlatform(0x2202, pos, scale, 15f, 0f, 0f, PlatformType.MovePoint,
            new EntityMotion.MovePoint { MovePointId = new AssetId(evilMp1Id), Speed = 5f });

        // 2. Mixed: Legacy PLAT -> EvilHop MovePointAsset, and EvilHop Platform -> Legacy AssetMVPT
        var legacyToEvilPlat = CreateLegacyPlatform(0x2203, pos, scale, 15f, 0f, 0f, PlatType.MovePoint,
            new Motion_MovePoint(GameVersion.BFBB, pos) { MovePoint = evilMp1Id, Speed = 5f });
        var evilToLegacyHost = CreateEvilHopPlatform(0x2204, pos, scale, 15f, 0f, 0f, PlatformType.MovePoint,
            new EntityMotion.MovePoint { MovePointId = new AssetId(legacyMp1Id), Speed = 5f });

        var legacyAdapter = Assert.IsType<PlatEntityRenderAdapter>(EntityRenderAdapter.Create(legacyPlat, null, context));
        var evilAdapter = Assert.IsType<EvilHopPlatEntityRenderAdapter>(
            EvilHopEntityRenderAdapter.Create(evilPlatHost, (PlatformAsset)evilPlatHost.EvilHopAsset, null, context));
        var legacyToEvilAdapter = Assert.IsType<PlatEntityRenderAdapter>(EntityRenderAdapter.Create(legacyToEvilPlat, null, context));
        var evilToLegacyAdapter = Assert.IsType<EvilHopPlatEntityRenderAdapter>(
            EvilHopEntityRenderAdapter.Create(evilToLegacyHost, (PlatformAsset)evilToLegacyHost.EvilHopAsset, null, context));

        legacyAdapter.CalculateTransformation(null);
        evilAdapter.CalculateTransformation(null);
        legacyToEvilAdapter.CalculateTransformation(null);
        evilToLegacyAdapter.CalculateTransformation(null);

        using var _ = UseMovementPreview(true);
        bool movedPastOrigin = false;
        for (int i = 0; i < 20; i++)
        {
            legacyAdapter.UpdateMovementPreview(10.0);
            evilAdapter.UpdateMovementPreview(10.0);
            legacyToEvilAdapter.UpdateMovementPreview(10.0);
            evilToLegacyAdapter.UpdateMovementPreview(10.0);

            Matrix expected = legacyAdapter.LocalWorld();
            AssertMatrixClose(expected, evilAdapter.LocalWorld());
            AssertMatrixClose(expected, legacyToEvilAdapter.LocalWorld());
            AssertMatrixClose(expected, evilToLegacyAdapter.LocalWorld());

            if (expected.TranslationVector.X > 1f)
                movedPastOrigin = true;
        }

        Assert.True(movedPastOrigin, "MovePoint platforms should advance along the move-point chain.");
    }

    [Theory]
    [InlineData(EMovementType.SlideAndRotate, EMechanismFlags.ReturnToStart)]
    [InlineData(EMovementType.SlideThenRotate, EMechanismFlags.None)]
    [InlineData(EMovementType.RotateThenSlide, EMechanismFlags.DontLoop)]
    public void Mechanism_FrameByFrameParity_PlatformAndButton(EMovementType movementType, EMechanismFlags loopMode)
    {
        var pos = new Vector3(3f, 4f, 5f);
        var scale = new Vector3(1.2f, 1.2f, 1.2f);

        var legacyMech = new Motion_Mechanism(GameVersion.BFBB)
        {
            MovementType = movementType,
            MovementLoopMode = loopMode,
            SlideAxis = Axis.Y,
            SlideDistance = 6f,
            SlideTime = 1.0f,
            SlideAccelTime = 0.2f,
            SlideDecelTime = 0.3f,
            RotateAxis = Axis.Z,
            RotateDistance = 90f,
            RotateTime = 0.8f,
            RotateAccelTime = 0.1f,
            RotateDecelTime = 0.2f,
            RetractDelay = 0.25f,
            PostRetractDelay = 0.15f
        };
        var legacyPlat = CreateLegacyPlatform(0x3001, pos, scale, 20f, 10f, 5f, PlatType.Mechanism, legacyMech);

        var evilMech = new EntityMotion.Mechanism
        {
            Movement = (EntityMotion.Mechanism.Sequence)(byte)movementType,
            Loop = (EntityMotion.Mechanism.LoopBehavior)(byte)loopMode,
            SlideAxis = EntityMotion.Mechanism.Axis.Y,
            SlideDistance = 6f,
            SlideTime = 1.0f,
            SlideAccelTime = 0.2f,
            SlideDecelTime = 0.3f,
            RotateAxis = EntityMotion.Mechanism.Axis.Z,
            RotateDistance = 90f,
            RotateTime = 0.8f,
            RotateAccelTime = 0.1f,
            RotateDecelTime = 0.2f,
            ReturnDelay = 0.25f,
            PostReturnDelay = 0.15f
        };
        var evilPlatHost = CreateEvilHopPlatform(0x3002, pos, scale, 20f, 10f, 5f, PlatformType.Mechanism, evilMech);

        var evilButton = new ButtonAsset
        {
            Id = new AssetId(0x3003),
            Name = "EVIL_BUTN",
            Position = new NumVector3(pos.X, pos.Y, pos.Z),
            Scale = new NumVector3(scale.X, scale.Y, scale.Z),
            Angle = new NumVector3(
                MathUtil.DegreesToRadians(20f),
                MathUtil.DegreesToRadians(10f),
                MathUtil.DegreesToRadians(5f)),
            Motion = evilMech
        };
        var evilButtonHost = AssetHost.FromEvilHop(evilButton, GameVersion.BFBB, Platform.GameCube);

        var legacyAdapter = Assert.IsType<PlatEntityRenderAdapter>(EntityRenderAdapter.Create(legacyPlat));
        var evilPlatAdapter = Assert.IsType<EvilHopPlatEntityRenderAdapter>(
            EvilHopEntityRenderAdapter.Create(evilPlatHost, (PlatformAsset)evilPlatHost.EvilHopAsset));
        var evilButtonAdapter = Assert.IsType<EvilHopMotionEntityRenderAdapter>(
            EvilHopEntityRenderAdapter.Create(evilButtonHost, evilButton));

        legacyAdapter.CalculateTransformation(null);
        evilPlatAdapter.CalculateTransformation(null);
        evilButtonAdapter.CalculateTransformation(null);

        using var _ = UseMovementPreview(true);
        for (int i = 0; i < 24; i++)
        {
            legacyAdapter.UpdateMovementPreview(12.0);
            evilPlatAdapter.UpdateMovementPreview(12.0);
            evilButtonAdapter.UpdateMovementPreview(12.0);

            AssertMatrixClose(legacyAdapter.PlatLocalRotation(), evilPlatAdapter.PlatLocalRotation());
            AssertMatrixClose(legacyAdapter.LocalWorld(), evilPlatAdapter.LocalWorld());
            AssertMatrixClose(legacyAdapter.PlatLocalRotation(), evilButtonAdapter.PlatLocalRotation());
            AssertMatrixClose(legacyAdapter.LocalWorld(), evilButtonAdapter.LocalWorld());
        }
    }

    [Fact]
    public void Pendulum_FrameByFrameParity_PlatformAndPendulumAsset()
    {
        var pos = new Vector3(-2f, 15f, 4f);
        var scale = new Vector3(1f, 1.5f, 1f);
        const float rangeDegrees = 45f;
        float rangeRadians = MathUtil.DegreesToRadians(rangeDegrees);

        var legacyPendMotion = new Motion_Pendulum(GameVersion.BFBB)
        {
            Length = 8f,
            Range = rangeDegrees,
            Period = 2.0f
        };
        var legacyPlat = CreateLegacyPlatform(0x4001, pos, scale, 0f, 0f, 0f, PlatType.Pendulum, legacyPendMotion);

        var evilPendMotion = new EntityMotion.Pendulum
        {
            Length = 8f,
            Range = rangeRadians,
            Period = 2.0f
        };
        var evilPlatHost = CreateEvilHopPlatform(0x4002, pos, scale, 0f, 0f, 0f, PlatformType.Pendulum, evilPendMotion);

        var evilPendAsset = new PendulumAsset
        {
            Id = new AssetId(0x4003),
            Name = "EVIL_PEND",
            Position = new NumVector3(pos.X, pos.Y, pos.Z),
            Scale = new NumVector3(scale.X, scale.Y, scale.Z),
            Angle = NumVector3.Zero,
            Motion = evilPendMotion
        };
        var evilPendHost = AssetHost.FromEvilHop(evilPendAsset, GameVersion.N100F, Platform.GameCube);

        var legacyAdapter = Assert.IsType<PlatEntityRenderAdapter>(EntityRenderAdapter.Create(legacyPlat));
        var evilPlatAdapter = Assert.IsType<EvilHopPlatEntityRenderAdapter>(
            EvilHopEntityRenderAdapter.Create(evilPlatHost, (PlatformAsset)evilPlatHost.EvilHopAsset));
        var evilPendAdapter = Assert.IsType<EvilHopMotionEntityRenderAdapter>(
            EvilHopEntityRenderAdapter.Create(evilPendHost, evilPendAsset));

        legacyAdapter.CalculateTransformation(null);
        evilPlatAdapter.CalculateTransformation(null);
        evilPendAdapter.CalculateTransformation(null);

        using var _ = UseMovementPreview(true);
        for (int i = 0; i < 16; i++)
        {
            legacyAdapter.UpdateMovementPreview(15.0);
            evilPlatAdapter.UpdateMovementPreview(15.0);
            evilPendAdapter.UpdateMovementPreview(15.0);

            AssertMatrixClose(legacyAdapter.PlatLocalRotation(), evilPlatAdapter.PlatLocalRotation());
            AssertMatrixClose(legacyAdapter.LocalWorld(), evilPlatAdapter.LocalWorld());
            AssertMatrixClose(legacyAdapter.PlatLocalRotation(), evilPendAdapter.PlatLocalRotation());
            AssertMatrixClose(legacyAdapter.LocalWorld(), evilPendAdapter.LocalWorld());
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SkydomeTracking_ParityBetweenLegacyAndEvilHop(bool useY)
    {
        var pos = new Vector3(1f, 20f, 3f);
        var cameraPos = new Vector3(100f, 55f, -40f);
        var renderer = CreateHeadlessRendererWithCamera(cameraPos);

        const uint legacyId = 0x5001;
        const uint evilId = 0x5002;

        var legacyPlat = CreateLegacyPlatform(legacyId, pos, Vector3.One, 0f, 0f, 0f, PlatType.Mechanism,
            new Motion_Mechanism(GameVersion.BFBB));
        legacyPlat.Links =
        [
            new LegacyLink(GameVersion.BFBB)
            {
                EventSendBFBB = EventBFBB.SetasSkydome,
                TargetAsset = legacyId,
                FloatParameter2 = useY ? 1f : 0f
            }
        ];

        var evilHost = CreateEvilHopPlatform(evilId, pos, Vector3.One, 0f, 0f, 0f, PlatformType.Mechanism,
            new EntityMotion.Mechanism());
        var evilPlat = (PlatformAsset)evilHost.EvilHopAsset;
        evilPlat.Links.Add(new EvilLink
        {
            DestinationEvent = (short)EventBFBB.SetasSkydome,
            DestinationAssetId = new AssetId(evilId),
            Params = ImmutableArray.Create<Parameter>(
                new FloatParameter(0f),
                new FloatParameter(useY ? 1f : 0f),
                new FloatParameter(0f),
                new FloatParameter(0f))
        });

        var legacyAdapter = Assert.IsType<PlatEntityRenderAdapter>(EntityRenderAdapter.Create(legacyPlat));
        var evilAdapter = Assert.IsType<EvilHopPlatEntityRenderAdapter>(
            EvilHopEntityRenderAdapter.Create(evilHost, evilPlat));

        legacyAdapter.CalculateTransformation(null);
        evilAdapter.CalculateTransformation(null);

        using var _ = UseMovementPreview(true);
        Matrix legacyWorld = legacyAdapter.LocalWorld(renderer);
        Matrix evilWorld = evilAdapter.LocalWorld(renderer);

        AssertMatrixClose(legacyWorld, evilWorld);
        Assert.Equal(cameraPos.X, evilWorld.TranslationVector.X, 1e-4f);
        Assert.Equal(useY ? cameraPos.Y : pos.Y, evilWorld.TranslationVector.Y, 1e-4f);
        Assert.Equal(cameraPos.Z, evilWorld.TranslationVector.Z, 1e-4f);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DrivenEntity_InheritsEvilHopPlatformMotion_ParityWithLegacy(bool useRotation)
    {
        var driverPos = new Vector3(5f, 0f, 5f);
        var childPos = new Vector3(8f, 2f, 5f);

        const uint legacyDriverId = 0x6001;
        const uint legacyChildId = 0x6002;
        const uint evilDriverId = 0x6101;
        const uint evilChildId = 0x6102;

        var legacyDriver = CreateLegacyPlatform(legacyDriverId, driverPos, Vector3.One, 0f, 0f, 0f, PlatType.Mechanism,
            new Motion_Mechanism(GameVersion.BFBB)
            {
                MovementType = EMovementType.SlideAndRotate,
                MovementLoopMode = EMechanismFlags.ReturnToStart,
                SlideAxis = Axis.X,
                SlideDistance = 10f,
                SlideTime = 1.0f,
                RotateAxis = Axis.Y,
                RotateDistance = 90f,
                RotateTime = 1.0f
            });

        var legacyChild = new AssetSIMP("LEGACY_CHILD", childPos, 0u)
        {
            assetID = legacyChildId,
            Links =
            [
                new LegacyLink(GameVersion.BFBB)
                {
                    EventSendBFBB = EventBFBB.Drivenby,
                    TargetAsset = legacyDriverId,
                    FloatParameter1 = useRotation ? 1f : 0f
                }
            ]
        };
        legacyChild.SetGame(GameVersion.BFBB);

        var evilDriverHost = CreateEvilHopPlatform(evilDriverId, driverPos, Vector3.One, 0f, 0f, 0f, PlatformType.Mechanism,
            new EntityMotion.Mechanism
            {
                Movement = EntityMotion.Mechanism.Sequence.SlideAndRotate,
                Loop = EntityMotion.Mechanism.LoopBehavior.ReturnToStart,
                SlideAxis = EntityMotion.Mechanism.Axis.X,
                SlideDistance = 10f,
                SlideTime = 1.0f,
                RotateAxis = EntityMotion.Mechanism.Axis.Y,
                RotateDistance = 90f,
                RotateTime = 1.0f
            });

        var evilChild = new SimpleObjectAsset
        {
            Id = new AssetId(evilChildId),
            Name = "EVIL_CHILD",
            Position = new NumVector3(childPos.X, childPos.Y, childPos.Z),
            Scale = NumVector3.One
        };
        evilChild.Links.Add(new EvilLink
        {
            DestinationEvent = (short)EventBFBB.Drivenby,
            DestinationAssetId = new AssetId(evilDriverId),
            Params = ImmutableArray.Create<Parameter>(
                new FloatParameter(useRotation ? 1f : 0f),
                new FloatParameter(0f),
                new FloatParameter(0f),
                new FloatParameter(0f))
        });
        var evilChildHost = AssetHost.FromEvilHop(evilChild, GameVersion.BFBB, Platform.GameCube);

        var context = new StubArchiveContext(
            AssetHost.FromLegacy(legacyDriver, Platform.GameCube),
            AssetHost.FromLegacy(legacyChild, Platform.GameCube),
            evilDriverHost,
            evilChildHost);

        var assetRenderer = new AssetRenderer(new HeadlessRenderContext(), findWhoTargets: null, archiveContext: context);
        var legacyDriverAdapter = Assert.IsType<PlatEntityRenderAdapter>(EntityRenderAdapter.Create(legacyDriver, assetRenderer, context));
        var legacyChildAdapter = EntityRenderAdapter.Create(legacyChild, assetRenderer, context);
        var evilDriverAdapter = Assert.IsType<EvilHopPlatEntityRenderAdapter>(
            EvilHopEntityRenderAdapter.Create(evilDriverHost, (PlatformAsset)evilDriverHost.EvilHopAsset, assetRenderer, context));
        var evilChildAdapter = EvilHopEntityRenderAdapter.Create(evilChildHost, evilChild, assetRenderer, context);

        assetRenderer.AddRenderAdapter(legacyDriverAdapter);
        assetRenderer.AddRenderAdapter(legacyChildAdapter);
        assetRenderer.AddRenderAdapter(evilDriverAdapter);
        assetRenderer.AddRenderAdapter(evilChildAdapter);

        legacyDriverAdapter.CalculateTransformation(null);
        legacyChildAdapter.CalculateTransformation(null);
        evilDriverAdapter.CalculateTransformation(null);
        evilChildAdapter.CalculateTransformation(null);

        using var _ = UseMovementPreview(true);
        for (int i = 0; i < 10; i++)
        {
            legacyDriverAdapter.UpdateMovementPreview(10.0);
            legacyChildAdapter.UpdateMovementPreview(10.0);
            evilDriverAdapter.UpdateMovementPreview(10.0);
            evilChildAdapter.UpdateMovementPreview(10.0);

            AssertMatrixClose(legacyChildAdapter.LocalWorld(), evilChildAdapter.LocalWorld());
        }
    }

    [Fact]
    public void Duplicator_MovePointOrbitAndUvPreview_ParityBetweenLegacyAndEvilHop()
    {
        const uint mvptId = 0x7001;
        const uint surfId = 0x7002;

        var mvpt = new MovePointAsset
        {
            Id = new AssetId(mvptId),
            Name = "DUPC_MVPT",
            Position = new NumVector3(10f, 3f, -5f),
            ZoneRadius = 4.5f
        };
        var surf = new SurfaceAsset
        {
            Id = new AssetId(surfId),
            Name = "DUPC_SURF"
        };
        surf.Uvfxs[0].TranslationSpeed = new NumVector3(1.5f, -0.5f, 0.25f);

        var context = new StubArchiveContext(
            AssetHost.FromEvilHop(mvpt, GameVersion.BFBB, Platform.GameCube),
            AssetHost.FromEvilHop(surf, GameVersion.BFBB, Platform.GameCube));

        var legacyVil = new AssetVIL("LEGACY_DUPC_VIL", new Vector3(1f, 2f, 3f), 0u, mvptId)
        {
            assetID = 0x7101,
            ScaleX = 1.5f,
            ScaleY = 1.5f,
            ScaleZ = 1.5f,
            Surface = surfId
        };
        legacyVil.SetGame(GameVersion.BFBB);
        var legacyVilAdapter = new VilEntityRenderAdapter(legacyVil, null, context);

        var evilDupc = new DuplicatorAsset
        {
            Id = new AssetId(0x7102),
            Name = "EVIL_DUPC"
        };
        evilDupc.Template.Position = new NumVector3(1f, 2f, 3f);
        evilDupc.Template.Scale = new NumVector3(1.5f, 1.5f, 1.5f);
        evilDupc.Template.MovePointId = new AssetId(mvptId);
        evilDupc.Template.Physical.SurfaceId = new AssetId(surfId);
        var evilDupcHost = AssetHost.FromEvilHop(evilDupc, GameVersion.BFBB, Platform.GameCube);

        var evilDupcAdapter = Assert.IsType<EvilHopDupcRenderAdapter>(
            DefaultAssetAdapterFactory.Instance.CreateRenderAdapter(evilDupcHost, null, context));

        legacyVilAdapter.CalculateTransformation(null);
        evilDupcAdapter.CalculateTransformation(null);

        using var _ = UseMovementPreview(true);
        for (int i = 0; i < 6; i++)
        {
            legacyVilAdapter.UpdateMovementPreview(30.0);
            evilDupcAdapter.UpdateMovementPreview(30.0);

            AssertMatrixClose(legacyVilAdapter.LocalWorld(), evilDupcAdapter.LocalWorld());
            Assert.Equal(legacyVilAdapter.UvAnimOffset.X, evilDupcAdapter.UvAnimOffset.X, 1e-4f);
            Assert.Equal(legacyVilAdapter.UvAnimOffset.Y, evilDupcAdapter.UvAnimOffset.Y, 1e-4f);
            Assert.Equal(legacyVilAdapter.UvAnimOffset.Z, evilDupcAdapter.UvAnimOffset.Z, 1e-4f);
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

    [Fact]
    public void TeleportDynamicAsset_TransformAdapter_ReadsWritesHidesAndInvalidatesLegacyMarker()
    {
        var archive = CreateHeadlessArchive();
        var renderContext = new HeadlessRenderContext();
        var assetRenderer = new AssetRenderer(renderContext);
        assetRenderer.RegisterSubscriptions(archive);

        var previousInvalidator = AssetServices.RenderInvalidator;
        var invalidator = new RecordingRenderInvalidator();
        AssetServices.RenderInvalidator = invalidator;

        try
        {
            const uint markerId = 0x8101;
            const uint teleportId = 0x8102;

            var legacyMarker = new AssetMRKR("LEGACY_TP_MRKR", new Vector3(4f, 5f, 6f))
            {
                assetID = markerId
            };
            var markerHost = AssetHost.FromLegacy(legacyMarker, Platform.GameCube);

            var teleport = new TeleportDynamicAsset
            {
                Id = new AssetId(teleportId),
                Name = "EVIL_TP_DYNA",
                MarkerId = new AssetId(markerId)
            };
            var teleportHost = AssetHost.FromEvilHop(teleport, GameVersion.BFBB, Platform.GameCube);

            archive.AddNewAssetHost(markerHost, 0);
            archive.AddNewAssetHost(teleportHost, 0);

            var transformAdapter = EvilHopAssetTransformAdapter.Create(teleportHost);
            Assert.NotNull(transformAdapter);
            Assert.Equal(new Vector3(4f, 5f, 6f), transformAdapter.Position);

            renderContext.CalculatedAdapters.Clear();
            Assert.False(markerHost.IsInvisible);
            Assert.False(legacyMarker.isInvisible);

            int markerNotifyCount = 0;
            markerHost.AssetPropertyChanged += _ => markerNotifyCount++;

            transformAdapter.Position = new Vector3(20f, 30f, 40f);

            Assert.Equal(20f, (float)legacyMarker.PositionX, 1e-4f);
            Assert.Equal(30f, (float)legacyMarker.PositionY, 1e-4f);
            Assert.Equal(40f, (float)legacyMarker.PositionZ, 1e-4f);
            Assert.Equal(new Vector3(20f, 30f, 40f), transformAdapter.Position);
            Assert.True(markerHost.IsInvisible);
            Assert.True(legacyMarker.isInvisible);
            Assert.Equal(0, markerNotifyCount);
            Assert.Contains(legacyMarker, invalidator.RecalculatedAssets);
            Assert.DoesNotContain(renderContext.CalculatedAdapters, a => a.AssetID == markerId);
        }
        finally
        {
            AssetServices.RenderInvalidator = previousInvalidator;
        }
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

        public void CollectReferencedTransformAssets(
            IReadOnlySet<uint> movedAssetIDs,
            IReadOnlySet<uint> movedMarkerIDs,
            ICollection<LegacyAsset> destination) { }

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
        Assert.Null(EvilHopHostLookups.ResolveLegacyAttachAsset(dupcHost));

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
