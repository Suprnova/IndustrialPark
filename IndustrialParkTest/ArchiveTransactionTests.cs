using IndustrialPark.ArchiveEditors;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using Xunit;

namespace IndustrialParkTest;

public class ArchiveTransactionTests
{
    private sealed class FakeArchive
    {
        public string Name { get; }
        public int BeginCount { get; private set; }
        public int EndCount { get; private set; }
        public bool InTransaction { get; private set; }
        public List<IReadOnlyList<uint>> RemovedBatches { get; } = [];
        public List<string> Events { get; } = [];

        public FakeArchive(string name)
        {
            Name = name;
        }

        public TransactionScope BeginTransactionScope()
        {
            return new TransactionScope(
                () =>
                {
                    BeginCount++;
                    InTransaction = true;
                    Events.Add("begin");
                },
                () =>
                {
                    EndCount++;
                    InTransaction = false;
                    Events.Add("end");
                });
        }

        public void RemoveAssets(IReadOnlyList<uint> assetIDs)
        {
            Assert.True(InTransaction);
            RemovedBatches.Add([.. assetIDs]);
            Events.Add($"remove:{string.Join(",", assetIDs)}");
        }
    }

    private static AssetGeneric CreateAsset(string name) => new(name, AssetType.RawImage, [1]);

    [Fact]
    public void DeleteAssets_SameArchiveMultiDelete_BatchesInSingleTransactionAndDeduplicates()
    {
        var archive = new FakeArchive("level");
        var markerA = CreateAsset("marker_a");
        var markerB = CreateAsset("marker_b");
        var duplicateA = CreateAsset("marker_a");

        ArchiveEditorManager.DeleteAssets(
            [markerA, markerB, duplicateA],
            _ => archive,
            a => a.BeginTransactionScope(),
            (a, ids) => a.RemoveAssets(ids));

        Assert.Equal(1, archive.BeginCount);
        Assert.Equal(1, archive.EndCount);
        Assert.False(archive.InTransaction);
        Assert.Single(archive.RemovedBatches);
        Assert.Equal(new[] { markerA.assetID, markerB.assetID }, archive.RemovedBatches[0]);
        Assert.Equal(
            new[] { "begin", $"remove:{markerA.assetID},{markerB.assetID}", "end" },
            archive.Events);
    }

    [Fact]
    public void DeleteAssets_CrossArchive_GroupsPerArchiveWithOneScopeEach()
    {
        var archive1 = new FakeArchive("archive1");
        var archive2 = new FakeArchive("archive2");
        var a1 = CreateAsset("a1");
        var b1 = CreateAsset("b1");
        var a2 = CreateAsset("a2");
        var b2 = CreateAsset("b2");

        var owners = new Dictionary<Asset, FakeArchive>
        {
            [a1] = archive1,
            [b1] = archive2,
            [a2] = archive1,
            [b2] = archive2
        };

        var dispatchOrder = new List<string>();

        ArchiveEditorManager.DeleteAssets(
            [a1, b1, a2, b2],
            asset => owners.GetValueOrDefault(asset),
            a => a.BeginTransactionScope(),
            (a, ids) =>
            {
                dispatchOrder.Add(a.Name);
                a.RemoveAssets(ids);
            });

        Assert.Equal(new[] { "archive1", "archive2" }, dispatchOrder);

        Assert.Equal(1, archive1.BeginCount);
        Assert.Equal(1, archive1.EndCount);
        Assert.Single(archive1.RemovedBatches);
        Assert.Equal(new[] { a1.assetID, a2.assetID }, archive1.RemovedBatches[0]);

        Assert.Equal(1, archive2.BeginCount);
        Assert.Equal(1, archive2.EndCount);
        Assert.Single(archive2.RemovedBatches);
        Assert.Equal(new[] { b1.assetID, b2.assetID }, archive2.RemovedBatches[0]);
    }

    [Fact]
    public void DeleteAssets_SkipsNullAssetsMissingArchivesAndNullSequence()
    {
        var archive = new FakeArchive("valid");
        var owned = CreateAsset("owned_asset");
        var orphan = CreateAsset("orphan_asset");

        ArchiveEditorManager.DeleteAssets<FakeArchive>(
            null,
            _ => archive,
            a => a.BeginTransactionScope(),
            (a, ids) => a.RemoveAssets(ids));

        Assert.Equal(0, archive.BeginCount);
        Assert.Equal(0, archive.EndCount);

        ArchiveEditorManager.DeleteAssets(
            [null, orphan, owned, null],
            asset => ReferenceEquals(asset, owned) ? archive : null,
            a => a.BeginTransactionScope(),
            (a, ids) => a.RemoveAssets(ids));

        Assert.Equal(1, archive.BeginCount);
        Assert.Equal(1, archive.EndCount);
        Assert.Single(archive.RemovedBatches);
        Assert.Equal(new[] { owned.assetID }, archive.RemovedBatches[0]);
    }

    [Fact]
    public void DeleteAssets_WhenRemoveAssetsThrows_ClosesTransactionScope()
    {
        var archive = new FakeArchive("throwing");
        var asset = CreateAsset("boom");

        Assert.Throws<InvalidOperationException>(() =>
            ArchiveEditorManager.DeleteAssets(
                [asset],
                _ => archive,
                a => a.BeginTransactionScope(),
                (_, _) => throw new InvalidOperationException("remove failed")));

        Assert.Equal(1, archive.BeginCount);
        Assert.Equal(1, archive.EndCount);
        Assert.False(archive.InTransaction);
    }

    [Fact]
    public void TransactionScope_DisposesOnException()
    {
        int beginCount = 0;
        int endCount = 0;

        Assert.Throws<InvalidOperationException>((Action)(() =>
        {
            using (new TransactionScope(() => beginCount++, () => endCount++))
            {
                Assert.Equal(1, beginCount);
                Assert.Equal(0, endCount);
                throw new InvalidOperationException("handler failed");
            }
        }));

        Assert.Equal(1, beginCount);
        Assert.Equal(1, endCount);
    }

    [Fact]
    public void TransactionScope_DoubleDisposeIsIdempotent()
    {
        int beginCount = 0;
        int endCount = 0;

        var scope = new TransactionScope(() => beginCount++, () => endCount++);
        Assert.Equal(1, beginCount);
        Assert.Equal(0, endCount);

        scope.Dispose();
        scope.Dispose();

        Assert.Equal(1, beginCount);
        Assert.Equal(1, endCount);
    }
}
