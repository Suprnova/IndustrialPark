using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Undo;
using SharpDX;
using System;
using System.Collections.Generic;
using Xunit;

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

        var trigger = new AssetTRIG("trigger", new Vector3(0f, 10f, 0f), AssetTemplate.Sphere_Trigger);
        var volume = new AssetVOLU("volume", new Vector3(0f, -2f, 0f), AssetTemplate.Volume_Sphere);

        AssetTransformer.DropAssets(raycast, undoHost, [trigger, volume]);

        Assert.Equal(0, raycastCalls);
        Assert.Empty(undoHost.Events);
        Assert.Equal(10f, (float)trigger.PositionY);
        Assert.Equal(-2f, (float)volume.PositionY);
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

        var assetHighA = new AssetMVPT("HIGH_A", new Vector3(1f, 20f, 3f), GameVersion.BFBB, AssetTemplate.MovePoint);
        var assetLowA = new AssetMVPT("LOW_A", new Vector3(1f, 4f, 3f), GameVersion.BFBB, AssetTemplate.MovePoint);
        var assetMidB = new AssetMVPT("MID_B", new Vector3(2f, 10f, 4f), GameVersion.BFBB, AssetTemplate.MovePoint);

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

    private sealed class FakeUndoTransactionHost(Func<Asset, object> ownerResolver) : IUndoTransactionHost
    {
        public List<string> Events { get; } = [];
        public List<object> BeganOwners { get; } = [];
        public List<object> EndedOwners { get; } = [];

        public object GetTransactionOwner(Asset asset) => ownerResolver(asset);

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
