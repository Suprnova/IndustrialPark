using EvilHop.Assets;
using EvilHop.Common;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.AssetEditors;
using IndustrialPark.Assets;
using IndustrialPark.Gizmos;
using SharpDX;
using System;
using System.Collections.Generic;
using System.IO;
using Xunit;
using IndustrialPark.Other;
using IndustrialPark.Rendering;
using IpAsset = IndustrialPark.Assets.Asset;
using NumVector3 = System.Numerics.Vector3;
using Vector3 = SharpDX.Vector3;

namespace IndustrialParkTest.AssetEditors;

public sealed class AssetEditorActionCoordinatorTests
{
    private sealed class FakeTransformAdapter(AssetHost host) : IAssetTransformAdapter
    {
        public AssetHost Host { get; } = host;
        public uint AssetID => Host?.AssetID ?? 0u;
        public bool IsPositionable => true;
        public bool CanMove => true;
        public bool CanRotate { get; set; } = true;
        public bool CanScale { get; set; } = true;
        public bool HasBoxBounds => false;
        public bool IsCamera => false;
        public bool IsUiAsset => false;
        public bool IsMarker => false;
        public bool SyncTriggerMinimumWithPosition => false;
        public Vector3 Position { get; set; }
        public Vector3 GetScaleGizmoPosition() => Position;
        public Vector3 RotationEulerDegrees { get; set; }
        public Matrix GetRotationMatrix() => Matrix.Identity;
        public (Vector3 Forward, Vector3 Up, Vector3 Left) GetCameraOrientation() => (Vector3.UnitZ, Vector3.UnitY, Vector3.UnitX);
        public void ApplyCameraRotation(Vector3 forward, Vector3 up, Vector3 axis, float angleDegrees) { }
        public Vector3 Scale { get; set; } = Vector3.One;
        public (Vector3 Minimum, Vector3 Maximum) BoxBounds => (Vector3.Zero, Vector3.Zero);
        public void SetBoxAxisBounds(GizmoType axis, float boundA, float boundB) { }
        public void SetTriggerMinimumAxis(GizmoType axis, float value) { }
        public void SetTriggerMinimum(Vector3 value) { }
        public BoundingBox GetFallbackBoundingBox() => new(Vector3.Zero, Vector3.Zero);
    }

    private sealed class FakeTransformAdapterFactory(Func<AssetHost, IAssetTransformAdapter> create) : IAssetTransformAdapterFactory
    {
        public int CallCount { get; private set; }

        public IAssetTransformAdapter CreateTransformAdapter(AssetHost host)
        {
            CallCount++;
            return create(host);
        }
    }

    private static void WireTeleportMarkerLookups(AssetHost teleportHost, AssetHost markerHost, MarkerAsset marker)
    {
        uint markerId = marker.Id.Value;
        EvilHopHostLookups.SetMarkerPositionLookup(teleportHost, id => id == markerId ? marker.Position : null);
        EvilHopHostLookups.SetMarkerPositionWriter(teleportHost, (id, pos) =>
            id == markerId && EvilHopHostLookups.TryWriteMarkerPosition(markerHost, pos));
        EvilHopHostLookups.SetMarkerHostLookup(teleportHost, id => id == markerId ? markerHost : null);
    }

    [Fact]
    public void BoxTrigger_CopyAndPaste_BlockedWithLegacyWarningsAndNoMutationOrNotification()
    {
        var boxTrigger = new TriggerAsset
        {
            Id = new AssetId(0x61000001u),
            Name = "BOX_TRIG",
            Kind = TriggerAsset.Shape.Box,
            Position = new NumVector3(1f, 2f, 3f),
            TriggerPosition0 = new NumVector3(-5f, -6f, -7f),
            TriggerPosition1 = new NumVector3(5f, 6f, 7f)
        };
        var host = AssetHost.FromEvilHop(boxTrigger, GameVersion.BFBB, Platform.GameCube);

        int notifyCount = 0;
        host.AssetPropertyChanged += _ => notifyCount++;

        var warnings = new List<string>();
        var coordinator = new AssetTransformationCoordinator(DefaultAssetTransformAdapterFactory.Instance, warnings.Add);

        AssetTransformation copied = coordinator.GetHostTransformation(host);
        Assert.Null(copied);

        var paste = new AssetTransformation
        {
            _positionX = 100f,
            _positionY = 200f,
            _positionZ = 300f,
            _scaleSingle = 42f,
            _scaleSfxMax = 84f
        };
        bool pasted = coordinator.SetHostTransformation(host, paste);
        Assert.False(pasted);

        Assert.Equal(
            [
                "Cannot copy transformation for box triggers",
                "Cannot paste transformation for box triggers"
            ],
            warnings);
        Assert.Equal(0, notifyCount);
        Assert.Equal(new NumVector3(1f, 2f, 3f), boxTrigger.Position);
        Assert.Equal(new NumVector3(-5f, -6f, -7f), boxTrigger.TriggerPosition0);
        Assert.Equal(new NumVector3(5f, 6f, 7f), boxTrigger.TriggerPosition1);
    }

    [Fact]
    public void AssetTransformationCoordinator_InjectedFactory_DrivesCapabilityGetAndSetWithoutGlobalSingletons()
    {
        var host = AssetHost.FromEvilHop(
            new SimpleObjectAsset { Id = new AssetId(0x61000002u), Name = "FAKE_FACTORY_SIMP" },
            GameVersion.BFBB,
            Platform.GameCube);

        var fakeAdapter = new FakeTransformAdapter(host)
        {
            Position = new Vector3(10f, 20f, 30f),
            RotationEulerDegrees = new Vector3(90f, 180f, 45f),
            Scale = new Vector3(2f, 3f, 4f)
        };
        var warnings = new List<string>();
        var factory = new FakeTransformAdapterFactory(h => ReferenceEquals(h, host) ? fakeAdapter : null);
        var coordinator = new AssetTransformationCoordinator(factory, warnings.Add);

        Assert.True(coordinator.CanSetupCopyPasteTransformation(host));
        Assert.True(AssetEditorCapabilityResolver.CanSetupCopyPasteTransformation(host, coordinator));

        AssetTransformation read = coordinator.GetHostTransformation(host);
        Assert.NotNull(read);
        Assert.Equal(10f, read._positionX);
        Assert.Equal(20f, read._positionY);
        Assert.Equal(30f, read._positionZ);
        Assert.Equal(MathUtil.DegreesToRadians(90f), read._yaw, 4);
        Assert.Equal(MathUtil.DegreesToRadians(180f), read._pitch, 4);
        Assert.Equal(MathUtil.DegreesToRadians(45f), read._roll, 4);
        Assert.Equal(2f, read._scaleX);
        Assert.Equal(3f, read._scaleY);
        Assert.Equal(4f, read._scaleZ);

        var notifications = new List<bool>();
        host.AssetPropertyChanged += notifications.Add;

        var updated = new AssetTransformation
        {
            _positionX = -1f,
            _positionY = -2f,
            _positionZ = -3f,
            _yaw = MathUtil.DegreesToRadians(30f),
            _pitch = MathUtil.DegreesToRadians(60f),
            _roll = MathUtil.DegreesToRadians(120f),
            _scaleX = 5f,
            _scaleY = 6f,
            _scaleZ = 7f
        };

        Assert.True(coordinator.SetHostTransformation(host, updated));
        Assert.Equal(new Vector3(-1f, -2f, -3f), fakeAdapter.Position);
        Assert.Equal(30f, fakeAdapter.RotationEulerDegrees.X, 4);
        Assert.Equal(60f, fakeAdapter.RotationEulerDegrees.Y, 4);
        Assert.Equal(120f, fakeAdapter.RotationEulerDegrees.Z, 4);
        Assert.Equal(new Vector3(5f, 6f, 7f), fakeAdapter.Scale);
        Assert.Equal([true], notifications);
        Assert.Equal(4, factory.CallCount);
        Assert.Empty(warnings);

        // Null adapter returned by factory disables capability, get, and set cleanly
        var nullFactory = new FakeTransformAdapterFactory(_ => null);
        var nullCoordinator = new AssetTransformationCoordinator(nullFactory, warnings.Add);
        Assert.False(nullCoordinator.CanSetupCopyPasteTransformation(host));
        Assert.Null(nullCoordinator.GetHostTransformation(host));
        Assert.False(nullCoordinator.SetHostTransformation(host, updated));
        Assert.Equal(3, nullFactory.CallCount);
    }

    [Theory]
    [InlineData(TriggerAsset.Shape.Sphere)]
    [InlineData(TriggerAsset.Shape.VSphere)]
    public void SphereAndVSphereTrigger_CopyAndPaste_RoundTripsAndPreservesUnusedComponents(TriggerAsset.Shape shape)
    {
        var source = new TriggerAsset
        {
            Id = new AssetId(0x61000010u),
            Name = "SRC_SPHERE_TRIG",
            Kind = shape,
            Position = new NumVector3(999f, 888f, 777f),
            TriggerPosition0 = new NumVector3(10f, 20f, 30f),
            TriggerPosition1 = new NumVector3(7.5f, 11f, 13f)
        };
        var sourceHost = AssetHost.FromEvilHop(source, GameVersion.BFBB, Platform.GameCube);

        AssetTransformation copied = AssetTransformationCoordinator.Default.GetHostTransformation(sourceHost);
        Assert.NotNull(copied);
        Assert.Equal(10f, copied._positionX);
        Assert.Equal(20f, copied._positionY);
        Assert.Equal(30f, copied._positionZ);
        Assert.Equal(7.5f, copied._scaleX);
        Assert.Equal(7.5f, copied._scaleY);
        Assert.Equal(7.5f, copied._scaleZ);
        Assert.Equal(7.5f, copied._scaleSingle);
        Assert.Equal(7.5f, copied._scaleSfxMin);
        Assert.Equal(7.5f, copied._scaleSfxMax);

        var target = new TriggerAsset
        {
            Id = new AssetId(0x61000011u),
            Name = "DST_SPHERE_TRIG",
            Kind = shape,
            Position = NumVector3.Zero,
            TriggerPosition0 = NumVector3.Zero,
            TriggerPosition1 = new NumVector3(1f, 22f, 33f)
        };
        var targetHost = AssetHost.FromEvilHop(target, GameVersion.BFBB, Platform.GameCube);

        var notifications = new List<bool>();
        targetHost.AssetPropertyChanged += notifications.Add;

        Assert.True(AssetTransformationCoordinator.Default.SetHostTransformation(targetHost, copied));
        Assert.Equal([true], notifications);
        Assert.Equal(new NumVector3(10f, 20f, 30f), target.Position);
        Assert.Equal(new NumVector3(10f, 20f, 30f), target.TriggerPosition0);
        Assert.Equal(new NumVector3(7.5f, 22f, 33f), target.TriggerPosition1);

        var renderAdapter = new EvilHopTriggerEntityRenderAdapter(targetHost, target);
        renderAdapter.CalculateTransformation(null);
        Assert.Equal(new Vector3(10f, 20f, 30f), renderAdapter.GetBoundingBox().Center);
    }

    [Fact]
    public void CylinderTrigger_CopyAndPaste_RoundTripsRadiusAndHeightAndPreservesZ()
    {
        var source = new TriggerAsset
        {
            Id = new AssetId(0x61000020u),
            Name = "SRC_CYL_TRIG",
            Kind = TriggerAsset.Shape.Cylinder,
            Position = new NumVector3(500f, 600f, 700f),
            TriggerPosition0 = new NumVector3(-3f, 4f, -5f),
            TriggerPosition1 = new NumVector3(4.25f, 9.5f, 17f)
        };
        var sourceHost = AssetHost.FromEvilHop(source, GameVersion.BFBB, Platform.GameCube);

        AssetTransformation copied = AssetTransformationCoordinator.Default.GetHostTransformation(sourceHost);
        Assert.NotNull(copied);
        Assert.Equal(-3f, copied._positionX);
        Assert.Equal(4f, copied._positionY);
        Assert.Equal(-5f, copied._positionZ);
        Assert.Equal(4.25f, copied._scaleX);
        Assert.Equal(4.25f, copied._scaleY);
        Assert.Equal(4.25f, copied._scaleZ);
        Assert.Equal(4.25f, copied._scaleSingle);
        Assert.Equal(4.25f, copied._scaleSfxMin);
        Assert.Equal(9.5f, copied._scaleSfxMax);

        var target = new TriggerAsset
        {
            Id = new AssetId(0x61000021u),
            Name = "DST_CYL_TRIG",
            Kind = TriggerAsset.Shape.Cylinder,
            Position = NumVector3.Zero,
            TriggerPosition0 = NumVector3.Zero,
            TriggerPosition1 = new NumVector3(1f, 2f, 99f)
        };
        var targetHost = AssetHost.FromEvilHop(target, GameVersion.BFBB, Platform.GameCube);

        var notifications = new List<bool>();
        targetHost.AssetPropertyChanged += notifications.Add;

        Assert.True(AssetTransformationCoordinator.Default.SetHostTransformation(targetHost, copied));
        Assert.Equal([true], notifications);
        Assert.Equal(new NumVector3(-3f, 4f, -5f), target.Position);
        Assert.Equal(new NumVector3(-3f, 4f, -5f), target.TriggerPosition0);
        Assert.Equal(new NumVector3(4.25f, 9.5f, 99f), target.TriggerPosition1);
    }

    [Fact]
    public void LightAsset_CopyAndPaste_RoundTripsPositionAndRadius()
    {
        var source = new LightAsset
        {
            Id = new AssetId(0x61000030u),
            Name = "SRC_LITE",
            Position = new NumVector3(3f, 6f, 9f),
            Radius = 18.5f
        };
        var sourceHost = AssetHost.FromEvilHop(source, GameVersion.BFBB, Platform.GameCube);

        AssetTransformation copied = AssetTransformationCoordinator.Default.GetHostTransformation(sourceHost);
        Assert.NotNull(copied);
        Assert.Equal(3f, copied._positionX);
        Assert.Equal(6f, copied._positionY);
        Assert.Equal(9f, copied._positionZ);
        Assert.Equal(18.5f, copied._scaleX);
        Assert.Equal(18.5f, copied._scaleY);
        Assert.Equal(18.5f, copied._scaleZ);
        Assert.Equal(18.5f, copied._scaleSingle);
        Assert.Equal(18.5f, copied._scaleSfxMin);
        Assert.Equal(18.5f, copied._scaleSfxMax);

        var target = new LightAsset
        {
            Id = new AssetId(0x61000031u),
            Name = "DST_LITE",
            Position = NumVector3.Zero,
            Radius = 1f
        };
        var targetHost = AssetHost.FromEvilHop(target, GameVersion.BFBB, Platform.GameCube);

        var notifications = new List<bool>();
        targetHost.AssetPropertyChanged += notifications.Add;

        Assert.True(AssetTransformationCoordinator.Default.SetHostTransformation(targetHost, copied));
        Assert.Equal([true], notifications);
        Assert.Equal(new NumVector3(3f, 6f, 9f), target.Position);
        Assert.Equal(18.5f, target.Radius);
    }

    [Fact]
    public void EvilSoundFXAsset_GetHostTransformation_PopulatesScaleSingleFromInnerRadius()
    {
        var sfx = new SoundFXAsset
        {
            Id = new AssetId(0x61000040u),
            Name = "E_SFX_SCALE_SINGLE",
            Position = new NumVector3(2f, 4f, 6f),
            InnerRadius = 5.5f,
            OuterRadius = 14.25f
        };
        var host = AssetHost.FromEvilHop(sfx, GameVersion.BFBB, Platform.GameCube);

        AssetTransformation copied = AssetTransformationCoordinator.Default.GetHostTransformation(host);
        Assert.NotNull(copied);
        Assert.Equal(2f, copied._positionX);
        Assert.Equal(4f, copied._positionY);
        Assert.Equal(6f, copied._positionZ);
        Assert.Equal(5.5f, copied._scaleSingle);
        Assert.Equal(5.5f, copied._scaleSfxMin);
        Assert.Equal(14.25f, copied._scaleSfxMax);
    }

    [Fact]
    public void TeleportDynamicAsset_SetHostTransformation_NotifiesLinkedMarkerHost()
    {
        const uint markerId = 0x61000050u;
        const uint teleportId = 0x61000051u;

        var marker = new MarkerAsset
        {
            Id = new AssetId(markerId),
            Name = "PASTE_TP_MRKR",
            Position = new NumVector3(1f, 2f, 3f)
        };
        var markerHost = AssetHost.FromEvilHop(marker, GameVersion.BFBB, Platform.GameCube);

        var teleport = new TeleportDynamicAsset
        {
            Id = new AssetId(teleportId),
            Name = "PASTE_TP_DYNA",
            MarkerId = new AssetId(markerId)
        };
        var teleportHost = AssetHost.FromEvilHop(teleport, GameVersion.BFBB, Platform.GameCube);

        WireTeleportMarkerLookups(teleportHost, markerHost, marker);

        var teleportNotifications = new List<bool>();
        var markerNotifications = new List<bool>();
        teleportHost.AssetPropertyChanged += teleportNotifications.Add;
        markerHost.AssetPropertyChanged += markerNotifications.Add;

        var paste = new AssetTransformation
        {
            _positionX = 12f,
            _positionY = 34f,
            _positionZ = 56f
        };

        Assert.True(AssetTransformationCoordinator.Default.SetHostTransformation(teleportHost, paste));
        Assert.Equal(new NumVector3(12f, 34f, 56f), marker.Position);
        Assert.True(markerHost.IsInvisible);
        Assert.Equal([true], teleportNotifications);
        Assert.Equal([true], markerNotifications);
    }

    [Fact]
    public void TeleportDynamicAsset_SetHostTransformation_ZeroOrUnresolvedMarkerId_DoesNotThrow()
    {
        var zeroTeleport = new TeleportDynamicAsset
        {
            Id = new AssetId(0x61000060u),
            Name = "PASTE_ZERO_TP",
            MarkerId = new AssetId(0u)
        };
        var zeroHost = AssetHost.FromEvilHop(zeroTeleport, GameVersion.BFBB, Platform.GameCube);

        var missingTeleport = new TeleportDynamicAsset
        {
            Id = new AssetId(0x61000061u),
            Name = "PASTE_MISSING_TP",
            MarkerId = new AssetId(0xDEADBEEFu)
        };
        var missingHost = AssetHost.FromEvilHop(missingTeleport, GameVersion.BFBB, Platform.GameCube);
        EvilHopHostLookups.SetMarkerPositionLookup(missingHost, _ => null);
        EvilHopHostLookups.SetMarkerPositionWriter(missingHost, (_, _) => false);
        EvilHopHostLookups.SetMarkerHostLookup(missingHost, _ => null);

        var zeroNotifications = new List<bool>();
        var missingNotifications = new List<bool>();
        zeroHost.AssetPropertyChanged += zeroNotifications.Add;
        missingHost.AssetPropertyChanged += missingNotifications.Add;

        var paste = new AssetTransformation
        {
            _positionX = 7f,
            _positionY = 8f,
            _positionZ = 9f
        };

        Assert.True(AssetTransformationCoordinator.Default.SetHostTransformation(zeroHost, paste));
        Assert.True(AssetTransformationCoordinator.Default.SetHostTransformation(missingHost, paste));
        Assert.Equal([true], zeroNotifications);
        Assert.Equal([true], missingNotifications);
    }

    private static AssetCSN CreateSyntheticCutscene(string assetName = "TEST_CSN")
    {
        byte[] topEntryBytes = [0x01, 0x02, 0x03, 0x04];
        byte[] data = new byte[0x1000];
        using (var ms = new MemoryStream(data))
        using (var bw = new BinaryWriter(ms))
        {
            bw.Write(new byte[] { (byte)'C', (byte)'T', (byte)'S', (byte)'N' });
            bw.Write(0x11223344u); // embeddedAssetID
            bw.Write(1u); // numData
            bw.Write(0u); // numTime
            bw.Write(0u); // maxModel
            bw.Write(0u); // maxBufEven
            bw.Write(0u); // maxBufOdd
            bw.Write(0x64u); // headerSize = 0x50 + numData*16 + 4
            bw.Write(0u); // visCount
            bw.Write(0u); // visSize
            bw.Write(0u); // breakCount
            bw.Write(0u); // pad

            // 1 AudioTrackV1 (0x20 bytes)
            bw.Write(new byte[0x20]);

            // 1 top-level CutsceneData header (16 bytes)
            bw.Write((uint)CutsceneDataType.Model);
            bw.Write(0x55667788u);
            bw.Write(topEntryBytes.Length);
            bw.Write(0x0800u);

            // total file size
            bw.Write((uint)data.Length);

            ms.Position = 0x0800;
            bw.Write(topEntryBytes);
        }

        var record = new AssetRecord
        {
            AssetID = 0x11223344u,
            AssetKind = new AssetKind(AssetType.Cutscene),
            Flags = AssetFlags.SourceFile,
            AssetName = assetName,
            Data = data,
            Game = GameVersion.BFBB,
            Platform = Platform.Xbox,
            FileSize = data.Length
        };

        IpAsset asset = AssetService.ConvertRecordToAsset(record, testBuild: false, out var error);
        Assert.Equal(ErrorReason.NoError, error.reason);
        return Assert.IsType<AssetCSN>(asset);
    }

    [Fact]
    public void TryPrepareCutsceneExport_CapturesSnapshotAndRejectsNullAssetArchiveOrPlatform()
    {
        AssetCSN csn = CreateSyntheticCutscene("GUARD_CSN");

        bool gcOk = AssetTransferPreparationService.TryPrepareCutsceneExport(
            () => csn,
            () => Platform.GameCube,
            out CutsceneExportInput gcInput,
            out Exception gcError);

        Assert.True(gcOk);
        Assert.Null(gcError);
        Assert.Same(csn, gcInput.TargetAsset);
        Assert.Equal("GUARD_CSN", gcInput.AssetName);
        Assert.Equal(Endianness.Big, gcInput.Endianness);
        Assert.NotNull(gcInput.Snapshot);
        Assert.Single(gcInput.Snapshot.Entries);

        bool xboxOk = AssetTransferPreparationService.TryPrepareCutsceneExport(
            () => csn,
            () => Platform.Xbox,
            out CutsceneExportInput xboxInput,
            out Exception xboxError);

        Assert.True(xboxOk);
        Assert.Null(xboxError);
        Assert.Equal(Endianness.Little, xboxInput.Endianness);

        // Null asset is captured cleanly
        bool nullAssetOk = AssetTransferPreparationService.TryPrepareCutsceneExport(
            () => null,
            () => Platform.GameCube,
            out _,
            out Exception nullAssetError);
        Assert.False(nullAssetOk);
        Assert.IsType<InvalidOperationException>(nullAssetError);

        // Null archive is captured cleanly
        Archive detachedArchive = null;
        bool nullArchiveOk = AssetTransferPreparationService.TryPrepareCutsceneExport(
            () => csn,
            () => detachedArchive?.Platform,
            out _,
            out Exception nullArchiveError);
        Assert.False(nullArchiveOk);
        Assert.IsType<InvalidOperationException>(nullArchiveError);

        // Null platform is captured cleanly
        bool nullPlatformOk = AssetTransferPreparationService.TryPrepareCutsceneExport(
            () => csn,
            () => null,
            out _,
            out Exception nullPlatformError);
        Assert.False(nullPlatformOk);
        Assert.IsType<InvalidOperationException>(nullPlatformError);

        // Exceptions during getter invocation are captured cleanly
        bool throwingOk = AssetTransferPreparationService.TryPrepareCutsceneExport(
            () => csn,
            () => throw new ObjectDisposedException("Archive"),
            out _,
            out Exception throwingError);
        Assert.False(throwingOk);
        Assert.IsType<ObjectDisposedException>(throwingError);
    }

    [Fact]
    public void TryCopyAndPasteHostTransformation_RoundTripsAndGuardsFailures()
    {
        // Null hosts are rejected without invoking clipboard delegates or setting errors
        Assert.False(AssetTransformationCoordinator.Default.TryCopyHostTransformation(
            null,
            _ => Assert.Fail("Clipboard writer should not be called for null host"),
            out Exception copyNullError));
        Assert.Null(copyNullError);

        Assert.False(AssetTransformationCoordinator.Default.TryPasteHostTransformation(
            null,
            () =>
            {
                Assert.Fail("Clipboard reader should not be called for null host");
                return string.Empty;
            },
            out Exception pasteNullError));
        Assert.Null(pasteNullError);

        // Valid round-trip via injected clipboard delegates
        var source = new LightAsset
        {
            Id = new AssetId(0x61000070u),
            Name = "CLIP_SRC_LITE",
            Position = new NumVector3(4f, 8f, 12f),
            Radius = 15.25f
        };
        var sourceHost = AssetHost.FromEvilHop(source, GameVersion.BFBB, Platform.GameCube);

        string clipboardBuffer = null;
        Assert.True(AssetTransformationCoordinator.Default.TryCopyHostTransformation(
            sourceHost,
            text => clipboardBuffer = text,
            out Exception copyError));
        Assert.Null(copyError);
        Assert.False(string.IsNullOrWhiteSpace(clipboardBuffer));

        var target = new LightAsset
        {
            Id = new AssetId(0x61000071u),
            Name = "CLIP_DST_LITE",
            Position = NumVector3.Zero,
            Radius = 1f
        };
        var targetHost = AssetHost.FromEvilHop(target, GameVersion.BFBB, Platform.GameCube);

        Assert.True(AssetTransformationCoordinator.Default.TryPasteHostTransformation(
            targetHost,
            () => clipboardBuffer,
            out Exception pasteError));
        Assert.Null(pasteError);
        Assert.Equal(new NumVector3(4f, 8f, 12f), target.Position);
        Assert.Equal(15.25f, target.Radius);

        // Clipboard writer failure is captured cleanly
        Assert.False(AssetTransformationCoordinator.Default.TryCopyHostTransformation(
            sourceHost,
            _ => throw new InvalidOperationException("Clipboard locked"),
            out Exception writeFailError));
        var writeEx = Assert.IsType<InvalidOperationException>(writeFailError);
        Assert.Equal("Clipboard locked", writeEx.Message);

        // Empty, null, and malformed JSON are captured cleanly
        foreach (string badPayload in new[] { null, "", "   ", "null", "{invalid-json" })
        {
            Assert.False(AssetTransformationCoordinator.Default.TryPasteHostTransformation(
                targetHost,
                () => badPayload,
                out Exception badPayloadError));
            Assert.NotNull(badPayloadError);
        }

        // Clipboard reader failure is captured cleanly
        Assert.False(AssetTransformationCoordinator.Default.TryPasteHostTransformation(
            targetHost,
            () => throw new InvalidOperationException("Clipboard unavailable"),
            out Exception readFailError));
        var readEx = Assert.IsType<InvalidOperationException>(readFailError);
        Assert.Equal("Clipboard unavailable", readEx.Message);

        // Host mutation exception during SetHostTransformation is captured in the same try/catch
        targetHost.AssetPropertyChanged += _ => throw new InvalidOperationException("Host update failed");
        Assert.False(AssetTransformationCoordinator.Default.TryPasteHostTransformation(
            targetHost,
            () => clipboardBuffer,
            out Exception hostMutationError));
        var mutationEx = Assert.IsType<InvalidOperationException>(hostMutationError);
        Assert.Equal("Host update failed", mutationEx.Message);
    }

    [Fact]
    public void InternalAssetEditor_CreatePropertyChangeNotifier_NotifiesHostAndCallbacks()
    {
        var light = new LightAsset { Id = new AssetId(0x61000080u), Name = "NOTIFIER_LITE" };
        var host = AssetHost.FromEvilHop(light, GameVersion.BFBB, Platform.GameCube);

        int hostNotified = 0;
        int cacheInvalidated = 0;
        int gridRefreshed = 0;
        host.AssetPropertyChanged += _ => hostNotified++;

        var notifier = InternalAssetEditor.CreatePropertyChangeNotifier(
            () => host,
            () => cacheInvalidated++,
            () => gridRefreshed++);

        Assert.IsType<SingleAssetPropertyChangeNotifier>(notifier);
        notifier.NotifyPropertyChanged();

        Assert.Equal(1, hostNotified);
        Assert.Equal(1, cacheInvalidated);
        Assert.Equal(1, gridRefreshed);
    }
}
