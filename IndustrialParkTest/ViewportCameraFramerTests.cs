using EvilHop;
using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Gizmos;
using SharpDX;
using System;
using System.Collections.Generic;
using Xunit;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialParkTest;

public class ViewportCameraFramerTests
{
    private sealed class FakeBoundingBoxProvider(Dictionary<uint, BoundingBox> boxes = null) : IAssetBoundingBoxProvider
    {
        private readonly Dictionary<uint, BoundingBox> boxes = boxes ?? [];

        public int LookupCount { get; private set; }
        public List<uint> LookedUpAssetIds { get; } = [];

        public bool TryGetBoundingBox(uint assetID, out BoundingBox box)
        {
            LookupCount++;
            LookedUpAssetIds.Add(assetID);
            return boxes.TryGetValue(assetID, out box);
        }
    }

    private sealed class FakeTransformAdapter : IAssetTransformAdapter
    {
        public AssetHost Host { get; init; }
        public uint AssetID { get; init; }
        public bool IsPositionable { get; init; }
        public bool CanMove { get; init; }
        public bool CanRotate { get; init; }
        public bool CanScale { get; init; }
        public bool HasBoxBounds { get; init; }
        public bool IsCamera { get; init; }
        public bool IsUiAsset { get; init; }
        public bool IsMarker { get; init; }
        public bool SyncTriggerMinimumWithPosition { get; init; }
        public Vector3 Position { get; set; }
        public Vector3 RotationEulerDegrees { get; set; }
        public Vector3 Scale { get; set; } = Vector3.One;
        public (Vector3 Minimum, Vector3 Maximum) BoxBounds { get; set; }
        public BoundingBox FallbackBoundingBox { get; init; } = new(new Vector3(-1f), new Vector3(1f));
        public int FallbackBoundingBoxCalls { get; private set; }

        public Vector3 GetScaleGizmoPosition() => Position;
        public Matrix GetRotationMatrix() => Matrix.Identity;
        public (Vector3 Forward, Vector3 Up, Vector3 Left) GetCameraOrientation() => (Vector3.UnitZ, Vector3.UnitY, Vector3.UnitX);
        public void ApplyCameraRotation(Vector3 forward, Vector3 up, Vector3 axis, float angleDegrees) { }
        public void SetBoxAxisBounds(GizmoType axis, float boundA, float boundB) { }
        public void SetTriggerMinimumAxis(GizmoType axis, float value) { }
        public void SetTriggerMinimum(Vector3 value) { }

        public BoundingBox GetFallbackBoundingBox()
        {
            FallbackBoundingBoxCalls++;
            return FallbackBoundingBox;
        }

        public void RefreshAttachmentState() { }
    }

    private sealed class FakeTransformAdapterFactory(Dictionary<AssetHost, IAssetTransformAdapter> adapters = null) : IAssetTransformAdapterFactory
    {
        private readonly Dictionary<AssetHost, IAssetTransformAdapter> adapters = adapters ?? [];

        public int CreateCalls { get; private set; }

        public IAssetTransformAdapter CreateTransformAdapter(AssetHost host)
        {
            CreateCalls++;
            return host != null && adapters.TryGetValue(host, out var adapter) ? adapter : null;
        }
    }

    private sealed class FakeClickableAsset(uint id, BoundingBox box) : IClickableAsset
    {
        public int BoundingBoxCallCount { get; private set; }
        public AssetSingle PositionX { get; set; }
        public AssetSingle PositionY { get; set; }
        public AssetSingle PositionZ { get; set; }
        public uint assetID => id;
        public bool isSelected => false;

        public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray) => null;

        public BoundingBox GetBoundingBox()
        {
            BoundingBoxCallCount++;
            return box;
        }
    }

    private sealed class FakePositionableOnlyAsset(uint id, float x, float y, float z) : IPositionableAsset
    {
        public AssetSingle PositionX { get; set; } = x;
        public AssetSingle PositionY { get; set; } = y;
        public AssetSingle PositionZ { get; set; } = z;
        public uint assetID => id;
        public bool isSelected => false;
    }

    private static void AssertFramedBox(SharpCamera camera, BoundingBox box)
    {
        Vector3 expectedCenter = SharpCamera.SanitizeFinite(box.Center);
        float radius = 0.5f * box.Size.Length();
        float expectedDistance = float.IsFinite(radius) ? 10f + radius : 10f;
        Vector3 expectedPos = expectedCenter - expectedDistance * camera.Forward;
        Assert.InRange(Vector3.Distance(expectedPos, camera.Position), 0f, 0.001f);
    }

    [Fact]
    public void SetPositionCamera_LegacyAssetCam_SetsBasisAndValidatesNulls()
    {
        var framer = new ViewportCameraFramer(new FakeTransformAdapterFactory());
        var camera = new SharpCamera();
        var cam = new AssetCAM("LEGACY_CAM", new Vector3(12f, 34f, 56f), AssetTemplate.Null)
        {
            NormalizedForwardX = 0f,
            NormalizedForwardY = 0f,
            NormalizedForwardZ = 1f,
            NormalizedUpX = 0f,
            NormalizedUpY = 1f,
            NormalizedUpZ = 0f,
        };

        Assert.Throws<ArgumentNullException>(() => framer.SetPositionCamera(null, cam));
        Assert.Throws<ArgumentNullException>(() => framer.SetPositionCamera(camera, null));

        int eventCount = 0;
        camera.CameraChangedEvent += _ => eventCount++;

        framer.SetPositionCamera(camera, cam);

        Assert.Equal(1, eventCount);
        Assert.Equal(new Vector3(12f, 34f, 56f), camera.Position);
        Assert.Equal(Vector3.UnitZ, camera.Forward);
        Assert.Equal(Vector3.UnitY, camera.Up);
    }

    [Fact]
    public void SetPositionFlyEntry_SetsBasisFromNegatedBackwardAndClearsRotationDirty()
    {
        var framer = new ViewportCameraFramer(new FakeTransformAdapterFactory());
        var camera = new SharpCamera();
        var frame = new FlyFrame
        {
            CameraPosition = new WireVector(5f, 10f, 15f),
            CameraNormalizedBackward = new WireVector(0f, 0f, -1f),
            CameraNormalizedUp = new WireVector(0f, 1f, 0f),
            CameraNormalizedRight = new WireVector(1f, 0f, 0f),
        };

        Assert.Throws<ArgumentNullException>(() => framer.SetPositionFlyEntry(null, frame));
        Assert.Throws<ArgumentNullException>(() => framer.SetPositionFlyEntry(camera, null));

        camera.AddYaw(45f);
        framer.SetPositionFlyEntry(camera, frame);

        Vector3 expectedForward = camera.Forward;
        Vector3 expectedUp = camera.Up;
        camera.Update();

        Assert.Equal(new Vector3(5f, 10f, 15f), camera.Position);
        Assert.Equal(Vector3.UnitZ, camera.Forward);
        Assert.Equal(expectedForward, camera.Forward);
        Assert.Equal(expectedUp, camera.Up);
    }

    [Fact]
    public void ShowAssetOnViewport_IClickableAsset_FramesBoundingBoxAndHandlesNull()
    {
        var framer = new ViewportCameraFramer(new FakeTransformAdapterFactory());
        var camera = new SharpCamera { Yaw = 25f, Pitch = -15f };

        Assert.Throws<ArgumentNullException>(() => framer.ShowAssetOnViewport(null, (IClickableAsset)null));

        int events = 0;
        camera.CameraChangedEvent += _ => events++;

        framer.ShowAssetOnViewport(camera, (IClickableAsset)null);
        Assert.Equal(0, events);

        var box = new BoundingBox(new Vector3(-20f, -2f, -4f), new Vector3(20f, 2f, 4f));
        var clickable = new FakeClickableAsset(10, box);
        framer.ShowAssetOnViewport(camera, (IClickableAsset)clickable);

        Assert.Equal(1, clickable.BoundingBoxCallCount);
        AssertFramedBox(camera, box);
    }

    [Fact]
    public void ShowAssetOnViewport_IPositionableAsset_UsesAssetCamThenProviderThenClickableThenPointFallback()
    {
        var providerBox = new BoundingBox(new Vector3(100f, 0f, 0f), new Vector3(110f, 10f, 10f));
        var provider = new FakeBoundingBoxProvider(new Dictionary<uint, BoundingBox> { [42] = providerBox });
        var framer = new ViewportCameraFramer(new FakeTransformAdapterFactory(), provider);
        var camera = new SharpCamera { Yaw = 10f, Pitch = -5f };

        // Null asset is a no-op even when a bounding-box provider is present.
        framer.ShowAssetOnViewport(camera, (IPositionableAsset)null, provider);
        Assert.Equal(0, provider.LookupCount);

        // AssetCAM routes directly to SetPositionCamera without consulting provider.
        var cam = new AssetCAM("POS_CAM", new Vector3(7f, 8f, 9f), AssetTemplate.Null)
        {
            NormalizedForwardX = 1f,
            NormalizedForwardY = 0f,
            NormalizedForwardZ = 0f,
            NormalizedUpX = 0f,
            NormalizedUpY = 1f,
            NormalizedUpZ = 0f,
        };
        framer.ShowAssetOnViewport(camera, (IPositionableAsset)cam);
        Assert.Equal(0, provider.LookupCount);
        Assert.Equal(new Vector3(7f, 8f, 9f), camera.Position);
        Assert.Equal(Vector3.UnitX, camera.Forward);

        // Provider hit frames provider box and does not invoke IClickableAsset.GetBoundingBox().
        var clickableHit = new FakeClickableAsset(42, new BoundingBox(new Vector3(-1f), new Vector3(1f)));
        framer.ShowAssetOnViewport(camera, (IPositionableAsset)clickableHit);
        Assert.Equal(1, provider.LookupCount);
        Assert.Equal(0, clickableHit.BoundingBoxCallCount);
        AssertFramedBox(camera, providerBox);

        // Provider miss on IClickableAsset falls back to IClickableAsset.GetBoundingBox().
        var clickableBox = new BoundingBox(new Vector3(10f, 20f, 30f), new Vector3(14f, 24f, 34f));
        var clickableMiss = new FakeClickableAsset(99, clickableBox);
        framer.ShowAssetOnViewport(camera, (IPositionableAsset)clickableMiss);
        Assert.Equal(2, provider.LookupCount);
        Assert.Equal(1, clickableMiss.BoundingBoxCallCount);
        AssertFramedBox(camera, clickableBox);

        // Provider miss on point-only IPositionableAsset frames sanitized position minus 10 * Forward.
        var pointAsset = new FakePositionableOnlyAsset(100, float.NaN, 25f, float.PositiveInfinity);
        Vector3 forward = camera.Forward;
        framer.ShowAssetOnViewport(camera, (IPositionableAsset)pointAsset);
        Assert.Equal(new Vector3(0f, 25f, 0f) - 10f * forward, camera.Position);
    }

    [Fact]
    public void ShowAssetOnViewport_AssetHost_RoutesLegacyCamAndEvilHopCameraWithoutFactoryOrProvider()
    {
        var factory = new FakeTransformAdapterFactory();
        var provider = new FakeBoundingBoxProvider();
        var framer = new ViewportCameraFramer(factory, provider);
        var camera = new SharpCamera();

        // Legacy AssetCAM host
        var legacyCam = new AssetCAM("HOST_LEGACY_CAM", new Vector3(1f, 2f, 3f), AssetTemplate.Null)
        {
            NormalizedForwardX = 0f,
            NormalizedForwardY = 0f,
            NormalizedForwardZ = 1f,
            NormalizedUpX = 0f,
            NormalizedUpY = 1f,
            NormalizedUpZ = 0f,
        };
        framer.ShowAssetOnViewport(camera, AssetHost.FromLegacy(legacyCam, Platform.GameCube));
        Assert.Equal(new Vector3(1f, 2f, 3f), camera.Position);
        Assert.Equal(Vector3.UnitZ, camera.Forward);

        // EvilHop CameraAsset host
        var evilCam = new FollowCameraAsset
        {
            Id = new AssetId(301),
            Name = "HOST_EVIL_CAM",
            Position = new NumVector3(30f, 40f, 50f),
            Forward = new NumVector3(1f, 0f, 0f),
            Up = new NumVector3(0f, 1f, 0f),
        };
        framer.ShowAssetOnViewport(camera, AssetHost.FromEvilHop(evilCam, GameVersion.BFBB, Platform.GameCube));
        Assert.Equal(new Vector3(30f, 40f, 50f), camera.Position);
        Assert.Equal(Vector3.UnitX, camera.Forward);

        Assert.Equal(0, provider.LookupCount);
        Assert.Equal(0, factory.CreateCalls);
    }

    [Fact]
    public void ShowAssetOnViewport_AssetHost_EvilHopVolumeAsset_FramesAdapterFallbackOrProviderOverride()
    {
        var volume = new VolumeAsset
        {
            Id = new AssetId(401),
            Name = "EVIL_VOLU",
            Shape = new VolumeAsset.Bound.Sphere { Center = new NumVector3(5f, 5f, 5f), Radius = 3f },
        };
        var host = AssetHost.FromEvilHop(volume, GameVersion.BFBB, Platform.GameCube);

        var adapterFallbackBox = new BoundingBox(new Vector3(2f, 2f, 2f), new Vector3(8f, 8f, 8f));
        var fakeAdapter = new FakeTransformAdapter
        {
            Host = host,
            AssetID = host.AssetID,
            HasBoxBounds = false,
            IsPositionable = true,
            Position = new Vector3(5f, 5f, 5f),
            FallbackBoundingBox = adapterFallbackBox,
        };
        var factory = new FakeTransformAdapterFactory(new Dictionary<AssetHost, IAssetTransformAdapter> { [host] = fakeAdapter });
        var emptyProvider = new FakeBoundingBoxProvider();
        var framer = new ViewportCameraFramer(factory, emptyProvider);
        var camera = new SharpCamera { Yaw = 20f, Pitch = -10f };

        // Provider miss -> VolumeAsset uses adapter fallback bounding box even when HasBoxBounds is false.
        framer.ShowAssetOnViewport(camera, host);
        Assert.Equal(1, emptyProvider.LookupCount);
        Assert.Equal(1, factory.CreateCalls);
        Assert.Equal(1, fakeAdapter.FallbackBoundingBoxCalls);
        AssertFramedBox(camera, adapterFallbackBox);

        // Method-level bounding-box provider overrides constructor provider and short-circuits factory lookup.
        var overrideBox = new BoundingBox(new Vector3(-50f, -50f, -50f), new Vector3(-40f, -40f, -40f));
        var overrideProvider = new FakeBoundingBoxProvider(new Dictionary<uint, BoundingBox> { [host.AssetID] = overrideBox });
        framer.ShowAssetOnViewport(camera, host, overrideProvider);
        Assert.Equal(1, overrideProvider.LookupCount);
        Assert.Equal(1, factory.CreateCalls);
        AssertFramedBox(camera, overrideBox);
    }

    [Fact]
    public void ShowAssetOnViewport_AssetHost_AdapterDrivenHostsCoverBoxPointNonPositionableNullAdapterAndNullHost()
    {
        var boxHost = AssetHost.FromEvilHop(
            new MarkerAsset { Id = new AssetId(501), Name = "BOX_HOST", Position = new NumVector3(1f, 2f, 3f) },
            GameVersion.BFBB,
            Platform.GameCube);
        var pointHost = AssetHost.FromEvilHop(
            new MarkerAsset { Id = new AssetId(502), Name = "POINT_HOST", Position = new NumVector3(10f, 20f, 30f) },
            GameVersion.BFBB,
            Platform.GameCube);
        var nonPosHost = AssetHost.FromEvilHop(
            new MarkerAsset { Id = new AssetId(503), Name = "NONPOS_HOST" },
            GameVersion.BFBB,
            Platform.GameCube);
        var unmappedHost = AssetHost.FromEvilHop(
            new MarkerAsset { Id = new AssetId(504), Name = "UNMAPPED_HOST" },
            GameVersion.BFBB,
            Platform.GameCube);

        var expectedBox = new BoundingBox(new Vector3(0f, 10f, 20f), new Vector3(6f, 16f, 26f));
        var boxAdapter = new FakeTransformAdapter
        {
            Host = boxHost,
            AssetID = boxHost.AssetID,
            HasBoxBounds = true,
            IsPositionable = true,
            FallbackBoundingBox = expectedBox,
        };
        var pointAdapter = new FakeTransformAdapter
        {
            Host = pointHost,
            AssetID = pointHost.AssetID,
            HasBoxBounds = false,
            IsPositionable = true,
            Position = new Vector3(10f, float.NaN, 30f),
        };
        var nonPosAdapter = new FakeTransformAdapter
        {
            Host = nonPosHost,
            AssetID = nonPosHost.AssetID,
            HasBoxBounds = false,
            IsPositionable = false,
            Position = new Vector3(999f, 999f, 999f),
        };

        var factory = new FakeTransformAdapterFactory(new Dictionary<AssetHost, IAssetTransformAdapter>
        {
            [boxHost] = boxAdapter,
            [pointHost] = pointAdapter,
            [nonPosHost] = nonPosAdapter,
        });
        var framer = new ViewportCameraFramer(factory);
        var camera = new SharpCamera { Yaw = 15f, Pitch = -10f };

        // 1. Box-bound adapter frames fallback bounding box.
        framer.ShowAssetOnViewport(camera, boxHost);
        Assert.Equal(1, boxAdapter.FallbackBoundingBoxCalls);
        AssertFramedBox(camera, expectedBox);

        // 2. Point-positionable adapter frames sanitized position minus 10 * Forward.
        Vector3 forward = camera.Forward;
        framer.ShowAssetOnViewport(camera, pointHost);
        Assert.Equal(new Vector3(10f, 0f, 30f) - 10f * forward, camera.Position);

        // 3. Non-positionable adapter leaves camera unchanged.
        Vector3 beforeNoOp = camera.Position;
        framer.ShowAssetOnViewport(camera, nonPosHost);
        Assert.Equal(beforeNoOp, camera.Position);

        // 4. Null adapter from factory leaves camera unchanged.
        framer.ShowAssetOnViewport(camera, unmappedHost);
        Assert.Equal(beforeNoOp, camera.Position);

        // 5. Null host is a no-op and does not invoke factory.
        int callsBeforeNull = factory.CreateCalls;
        framer.ShowAssetOnViewport(camera, (AssetHost)null);
        Assert.Equal(callsBeforeNull, factory.CreateCalls);
        Assert.Equal(beforeNoOp, camera.Position);
    }
}
