using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Undo;
using SharpDX;
using System;
using System.Collections.Generic;
using Xunit;
using EvilAssetId = EvilHop.Common.AssetId;
using EvilMarkerAsset = EvilHop.Assets.MarkerAsset;
using EvilTeleportDynamicAsset = EvilHop.Assets.TeleportDynamicAsset;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialParkTest;

public class AssetTransformerTests
{
    [Theory]
    [InlineData(10f, -2f, -2f, "second")]
    [InlineData(-2f, 10f, -2f, "first")]
    [InlineData(10f, 10f, 10f, "first")]
    public void DropAssetsProcessesLowestPositionFirst(float firstY, float secondY, float thirdY, string expected)
    {
        var raycast = new FakeRaycastProvider((_, _) => Vector3.Zero);
        var undoHost = new FakeUndoTransactionHost(_ => null);
        var assets = new[]
        {
            new ThrowingPositionAsset("first", firstY),
            new ThrowingPositionAsset("second", secondY),
            new ThrowingPositionAsset("third", thirdY)
        };

        var exception = Assert.Throws<InvalidOperationException>(() =>
            AssetTransformer.DropAssets(raycast, undoHost, [.. assets]));

        Assert.Equal(expected, exception.Message);
    }

    [Fact]
    public void DropAssetsSkipsTriggersAndVolumes()
    {
        int raycastCalls = 0;
        var raycast = new FakeRaycastProvider((_, _) =>
        {
            raycastCalls++;
            return new Vector3(0f, -100f, 0f);
        });
        var undoHost = new FakeUndoTransactionHost(_ => new object());

        var triggerHost = WaveCTestFixtures.CreateTriggerHost("trigger", EvilHop.Assets.TriggerAsset.Shape.Sphere, new Vector3(0f, 10f, 0f));
        var volumeHost = WaveCTestFixtures.CreateVolumeHost("volume");
        ((EvilHop.Assets.VolumeAsset)volumeHost.EvilHopAsset).Shape = new EvilHop.Assets.VolumeAsset.Bound.Box
        {
            Lower = new System.Numerics.Vector3(-1f, -2f, -1f),
            Upper = new System.Numerics.Vector3(1f, 2f, 1f)
        };

        AssetTransformer.DropAssets(raycast, undoHost, [triggerHost, volumeHost]);

        Assert.Equal(0, raycastCalls);
        Assert.Empty(undoHost.Events);
        Assert.Equal(10f, ((EvilHop.Assets.TriggerAsset)triggerHost.EvilHopAsset).Position.Y);
        Assert.Equal(-2f, ((EvilHop.Assets.VolumeAsset.Bound.Box)((EvilHop.Assets.VolumeAsset)volumeHost.EvilHopAsset).Shape).Lower.Y);
    }

    [Fact]
    public void DropAssetsUpdatesPositionYAndGroupsUndoTransactionsPerOwner()
    {
        var droppedIds = new List<uint>();
        var raycast = new FakeRaycastProvider((ray, ignoreAssetId) =>
        {
            droppedIds.Add(ignoreAssetId);
            return new Vector3(ray.Position.X, ray.Position.Y - 5f, ray.Position.Z);
        });

        var ownerA = new object();
        var ownerB = new object();

        var assetHighA = new AssetSIMP("HIGH_A", new Vector3(1f, 20f, 3f), AssetTemplate.Simple_Object);
        var assetLowA = new AssetSIMP("LOW_A", new Vector3(1f, 4f, 3f), AssetTemplate.Simple_Object);
        var assetMidB = new AssetSIMP("MID_B", new Vector3(2f, 10f, 4f), AssetTemplate.Simple_Object);

        var owners = new Dictionary<Asset, object>
        {
            [assetHighA] = ownerA,
            [assetLowA] = ownerA,
            [assetMidB] = ownerB
        };
        var undoHost = new FakeUndoTransactionHost(a => owners.GetValueOrDefault(a));

        AssetTransformer.DropAssets(raycast, undoHost, [assetHighA, assetMidB, assetLowA]);

        Assert.Equal([assetLowA.assetID, assetMidB.assetID, assetHighA.assetID], droppedIds);
        Assert.Equal(-1f, (float)assetLowA.PositionY);
        Assert.Equal(5f, (float)assetMidB.PositionY);
        Assert.Equal(15f, (float)assetHighA.PositionY);

        // Each owner should have BeginTransaction called once before EndTransaction.
        Assert.Equal(2, undoHost.BeganOwners.Count);
        Assert.Equal(2, undoHost.EndedOwners.Count);
        Assert.Contains(ownerA, undoHost.BeganOwners);
        Assert.Contains(ownerB, undoHost.BeganOwners);
        Assert.Contains(ownerA, undoHost.EndedOwners);
        Assert.Contains(ownerB, undoHost.EndedOwners);
    }

    [Fact]
    public void DropAssets_EvilHopTeleportDynamicAsset_SameArchiveMarker_OpensSingleTransactionAndNotifiesBothHosts()
    {
        const uint markerId = 0x51000001u;
        const uint teleportId = 0x51000002u;

        var marker = new EvilMarkerAsset
        {
            Id = new EvilAssetId(markerId),
            Name = "DROP_TP_MRKR",
            Position = new NumVector3(4f, 20f, 6f)
        };
        var markerHost = AssetHost.FromEvilHop(marker, GameVersion.BFBB, Platform.GameCube);

        var teleport = new EvilTeleportDynamicAsset
        {
            Id = new EvilAssetId(teleportId),
            Name = "DROP_TP_DYNA",
            MarkerId = new EvilAssetId(markerId)
        };
        var teleportHost = AssetHost.FromEvilHop(teleport, GameVersion.BFBB, Platform.GameCube);

        WireTeleportMarkerLookups(teleportHost, markerHost, marker);

        var sharedOwner = new object();
        var undoHost = new FakeUndoTransactionHost(
            _ => null,
            host => host == teleportHost || host == markerHost ? sharedOwner : null);

        var teleportNotifications = new List<bool>();
        var markerNotifications = new List<bool>();
        teleportHost.AssetPropertyChanged += hard =>
        {
            teleportNotifications.Add(hard);
            undoHost.Events.Add("NotifyTeleport");
        };
        markerHost.AssetPropertyChanged += hard =>
        {
            markerNotifications.Add(hard);
            undoHost.Events.Add("NotifyMarker");
        };

        var raycast = new FakeRaycastProvider((ray, _) => new Vector3(ray.Position.X, 3.5f, ray.Position.Z));

        AssetTransformer.DropAssets(raycast, undoHost, [teleportHost]);

        Assert.Equal(new NumVector3(4f, 3.5f, 6f), marker.Position);
        Assert.True(markerHost.IsInvisible);
        Assert.Equal([false], teleportNotifications);
        Assert.Equal([false], markerNotifications);
        Assert.Single(undoHost.BeganOwners);
        Assert.Single(undoHost.EndedOwners);
        Assert.Same(sharedOwner, undoHost.BeganOwners[0]);
        Assert.Same(sharedOwner, undoHost.EndedOwners[0]);
        Assert.Equal(["Begin", "NotifyTeleport", "NotifyMarker", "End"], undoHost.Events);
    }

    [Fact]
    public void DropAssets_EvilHopTeleportDynamicAsset_CrossArchiveMarker_OpensTransactionsForBothOwnersAndNotifiesBothHosts()
    {
        const uint markerId = 0x52000001u;
        const uint teleportId = 0x52000002u;

        var marker = new EvilMarkerAsset
        {
            Id = new EvilAssetId(markerId),
            Name = "CROSS_MRKR",
            Position = new NumVector3(-2f, 15f, 8f)
        };
        var markerHost = AssetHost.FromEvilHop(marker, GameVersion.BFBB, Platform.GameCube);

        var teleport = new EvilTeleportDynamicAsset
        {
            Id = new EvilAssetId(teleportId),
            Name = "CROSS_TP",
            MarkerId = new EvilAssetId(markerId)
        };
        var teleportHost = AssetHost.FromEvilHop(teleport, GameVersion.BFBB, Platform.GameCube);

        WireTeleportMarkerLookups(teleportHost, markerHost, marker);

        var teleportOwner = new object();
        var markerOwner = new object();
        var owners = new Dictionary<AssetHost, object>
        {
            [teleportHost] = teleportOwner,
            [markerHost] = markerOwner
        };
        var undoHost = new FakeUndoTransactionHost(
            _ => null,
            host => owners.GetValueOrDefault(host));

        var teleportNotifications = new List<bool>();
        var markerNotifications = new List<bool>();
        teleportHost.AssetPropertyChanged += hard =>
        {
            teleportNotifications.Add(hard);
            undoHost.Events.Add("NotifyTeleport");
        };
        markerHost.AssetPropertyChanged += hard =>
        {
            markerNotifications.Add(hard);
            undoHost.Events.Add("NotifyMarker");
        };

        var raycast = new FakeRaycastProvider((ray, _) => new Vector3(ray.Position.X, -1.25f, ray.Position.Z));

        AssetTransformer.DropAssets(raycast, undoHost, [teleportHost]);

        Assert.Equal(new NumVector3(-2f, -1.25f, 8f), marker.Position);
        Assert.True(markerHost.IsInvisible);
        Assert.Equal([false], teleportNotifications);
        Assert.Equal([false], markerNotifications);
        Assert.Equal(2, undoHost.BeganOwners.Count);
        Assert.Equal(2, undoHost.EndedOwners.Count);
        Assert.Contains(teleportOwner, undoHost.BeganOwners);
        Assert.Contains(markerOwner, undoHost.BeganOwners);
        Assert.Contains(teleportOwner, undoHost.EndedOwners);
        Assert.Contains(markerOwner, undoHost.EndedOwners);
        Assert.Equal(["Begin", "NotifyTeleport", "Begin", "NotifyMarker", "End", "End"], undoHost.Events);
    }

    [Fact]
    public void DropAssets_EvilHopTeleportDynamicAsset_MissingOrZeroMarkerId_DoesNotThrowOrOpenNullTransaction()
    {
        var zeroTeleport = new EvilTeleportDynamicAsset
        {
            Id = new EvilAssetId(0x53000001u),
            Name = "ZERO_TP",
            MarkerId = new EvilAssetId(0u)
        };
        var zeroHost = AssetHost.FromEvilHop(zeroTeleport, GameVersion.BFBB, Platform.GameCube);

        var missingTeleport = new EvilTeleportDynamicAsset
        {
            Id = new EvilAssetId(0x53000002u),
            Name = "MISSING_TP",
            MarkerId = new EvilAssetId(0xDEADBEEFu)
        };
        var missingHost = AssetHost.FromEvilHop(missingTeleport, GameVersion.BFBB, Platform.GameCube);

        EvilHopHostLookups.SetMarkerPositionLookup(missingHost, _ => null);
        EvilHopHostLookups.SetMarkerPositionWriter(missingHost, (_, _) => false);
        EvilHopHostLookups.SetMarkerHostLookup(missingHost, _ => null);

        var owner = new object();
        var undoHost = new FakeUndoTransactionHost(
            _ => null,
            host => host == zeroHost || host == missingHost ? owner : null);

        int zeroNotifies = 0;
        int missingNotifies = 0;
        zeroHost.AssetPropertyChanged += _ => zeroNotifies++;
        missingHost.AssetPropertyChanged += _ => missingNotifies++;

        var raycast = new FakeRaycastProvider((ray, _) => new Vector3(ray.Position.X, 0f, ray.Position.Z));

        AssetTransformer.DropAssets(raycast, undoHost, [zeroHost, missingHost]);

        Assert.Equal(1, zeroNotifies);
        Assert.Equal(1, missingNotifies);
        Assert.Single(undoHost.BeganOwners);
        Assert.Single(undoHost.EndedOwners);
        Assert.DoesNotContain(null, undoHost.BeganOwners);
        Assert.DoesNotContain(null, undoHost.EndedOwners);
    }

    private static void WireTeleportMarkerLookups(AssetHost teleportHost, AssetHost markerHost, EvilMarkerAsset marker)
    {
        uint markerId = marker.Id.Value;
        EvilHopHostLookups.SetMarkerPositionLookup(teleportHost, id => id == markerId ? marker.Position : null);
        EvilHopHostLookups.SetMarkerPositionWriter(teleportHost, (id, pos) =>
            id == markerId && EvilHopHostLookups.TryWriteMarkerPosition(markerHost, pos));
        EvilHopHostLookups.SetMarkerHostLookup(teleportHost, id => id == markerId ? markerHost : null);
    }

    private sealed class ThrowingPositionAsset(string name, float y) : IClickableAsset
    {
        public AssetSingle PositionX { get => throw new InvalidOperationException(name); set => throw new NotSupportedException(); }
        public AssetSingle PositionY { get; set; } = y;
        public AssetSingle PositionZ { get; set; }
        public uint assetID => 0;
        public bool isSelected => false;
        public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray) => throw new NotSupportedException();
        public BoundingBox GetBoundingBox() => throw new NotSupportedException();
    }

    private sealed class FakeRaycastProvider(Func<Ray, uint, Vector3> handler) : IRaycastProvider
    {
        public Vector3 GetRayIntersectionPosition(Ray ray, uint ignoreAssetID) => handler(ray, ignoreAssetID);
    }

    private sealed class FakeUndoTransactionHost(
        Func<Asset, object> ownerResolver,
        Func<AssetHost, object> hostOwnerResolver = null) : IUndoTransactionHost
    {
        public List<string> Events { get; } = [];
        public List<object> BeganOwners { get; } = [];
        public List<object> EndedOwners { get; } = [];

        public object GetTransactionOwner(Asset asset) => ownerResolver(asset);

        public object GetTransactionOwner(AssetHost host) =>
            hostOwnerResolver != null
                ? hostOwnerResolver(host)
                : (host?.LegacyAsset != null ? ownerResolver(host.LegacyAsset) : null);

        public void BeginTransaction(object owner)
        {
            BeganOwners.Add(owner);
            Events.Add("Begin");
        }

        public void EndTransaction(object owner)
        {
            EndedOwners.Add(owner);
            Events.Add("End");
        }

        public void AddActionToTransaction(object owner, IReversibleAction action) => Events.Add("Action");
    }
}
