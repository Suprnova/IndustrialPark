using EvilHop.Assets;
using EvilHop.Common;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using Xunit;
using NumVector3 = System.Numerics.Vector3;
using Vector3 = SharpDX.Vector3;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public sealed class AssetEditorActionCoordinatorTests
{
    private static void WithWarningNotifier(Action<string> notifier, Action action)
    {
        var previous = AssetServices.WarningNotifier;
        try
        {
            AssetServices.WarningNotifier = notifier;
            action();
        }
        finally
        {
            AssetServices.WarningNotifier = previous;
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
        WithWarningNotifier(warnings.Add, () =>
        {
            AssetTransformation copied = AssetEditorActionCoordinator.GetHostTransformation(host);
            Assert.Null(copied);

            var paste = new AssetTransformation
            {
                _positionX = 100f,
                _positionY = 200f,
                _positionZ = 300f,
                _scaleSingle = 42f,
                _scaleSfxMax = 84f
            };
            bool pasted = AssetEditorActionCoordinator.SetHostTransformation(host, paste);
            Assert.False(pasted);
        });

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

        AssetTransformation copied = AssetEditorActionCoordinator.GetHostTransformation(sourceHost);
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

        Assert.True(AssetEditorActionCoordinator.SetHostTransformation(targetHost, copied));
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

        AssetTransformation copied = AssetEditorActionCoordinator.GetHostTransformation(sourceHost);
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

        Assert.True(AssetEditorActionCoordinator.SetHostTransformation(targetHost, copied));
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

        AssetTransformation copied = AssetEditorActionCoordinator.GetHostTransformation(sourceHost);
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

        Assert.True(AssetEditorActionCoordinator.SetHostTransformation(targetHost, copied));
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

        AssetTransformation copied = AssetEditorActionCoordinator.GetHostTransformation(host);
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

        Assert.True(AssetEditorActionCoordinator.SetHostTransformation(teleportHost, paste));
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

        Assert.True(AssetEditorActionCoordinator.SetHostTransformation(zeroHost, paste));
        Assert.True(AssetEditorActionCoordinator.SetHostTransformation(missingHost, paste));
        Assert.Equal([true], zeroNotifications);
        Assert.Equal([true], missingNotifications);
    }
}
