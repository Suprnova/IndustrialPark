using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using IndustrialPark.ArchiveEditors.Other;

namespace IndustrialParkTest.Archives;

public class ArchiveWorkspaceCoordinatorTests
{
    private static Archive CreateArchive() =>
        new(Platform.GameCube, GameVersion.BFBB, DateTime.UtcNow, "", true, false);

    private static AssetHost AddTestHost(Archive archive, string name)
    {
        int layer = archive.LayerCount > 0 ? 0 : archive.AddLayer(LayerType.Default);
        var record = new AssetRecord(name, new AssetKind(AssetType.Marker), AssetFlags.None, [1, 2, 3, 4], archive.Game, archive.Platform);
        return archive.ImportAssetHosts([record], layer, overwrite: true)[0];
    }

    private static bool ContainsHost(Archive archive, AssetHost host) =>
        archive != null && host != null && archive.TryGetHost(host.AssetID, out var existing) && ReferenceEquals(existing, host);

    private sealed class FakeEditor(string name, Archive archive = null, bool targeted = false)
    {
        public string Name { get; } = name;
        public Archive Archive { get; } = archive;
        public bool Targeted { get; set; } = targeted;
        public List<AssetHost> Selected { get; } = [];
        public HashSet<AssetHost> Hidden { get; } = [];
        public List<IReadOnlyList<uint>> RemovedBatches { get; } = [];
        public int TransactionCount { get; set; }
        public int PropertyBatchCount { get; set; }
        public int PropertyBatchDisposedCount { get; set; }
        public int HeaderEdits { get; set; }
        public int PasteCount { get; set; }
    }

    [Theory]
    [InlineData(new[] { GameVersion.TSSM, GameVersion.TSSM }, new[] { GameVersion.Incredibles, GameVersion.TSSM }, GameVersion.TSSM)]
    [InlineData(new[] { GameVersion.BFBB }, new GameVersion[0], GameVersion.BFBB)]
    [InlineData(new[] { GameVersion.BFBB }, new[] { GameVersion.Incredibles, GameVersion.TSSM }, null)]
    [InlineData(new[] { GameVersion.Incredibles, GameVersion.TSSM }, new[] { GameVersion.Incredibles, GameVersion.TSSM }, null)]
    [InlineData(new GameVersion[0], new[] { GameVersion.Incredibles, GameVersion.TSSM }, null)]
    public void FindSharedGame_ReturnsTheOnlyOpenGameIfTheArchiveCanBelongToIt(
        GameVersion[] openGames, GameVersion[] candidates, GameVersion? expected) =>
        Assert.Equal(expected, ArchiveWorkspaceCoordinator.FindSharedGame(openGames, candidates));

    [Fact]
    public void GetTargetArchiveEditor_PrefersTargetedWithArchiveThenFallsBackToFirstWithArchive()
    {
        var a1 = CreateArchive();
        var a2 = CreateArchive();
        try
        {
            var empty = new FakeEditor("empty", null, targeted: true);
            var first = new FakeEditor("first", a1, targeted: false);
            var second = new FakeEditor("second", a2, targeted: true);

            Assert.Same(second, ArchiveWorkspaceCoordinator.GetTargetArchiveEditor(
                [empty, first, second], e => e.Targeted, e => e.Archive != null));

            second.Targeted = false;
            Assert.Null(ArchiveWorkspaceCoordinator.GetTargetArchiveEditor(
                [empty, first, second], e => e.Targeted, e => e.Archive != null));

            Assert.Null(ArchiveWorkspaceCoordinator.GetTargetArchiveEditor(
                [empty], e => e.Targeted, e => e.Archive != null));
        }
        finally
        {
            a1.Dispose();
            a2.Dispose();
        }
    }

    [Fact]
    public void FindEditorContainingHost_PrefersExactHostBeforeAssetIdFallback()
    {
        var a1 = CreateArchive();
        var a2 = CreateArchive();
        try
        {
            AssetHost h1 = AddTestHost(a1, "shared_name");
            AssetHost h2 = AddTestHost(a2, "shared_name");
            var e1 = new FakeEditor("e1", a1);
            var e2 = new FakeEditor("e2", a2);

            var found = ArchiveWorkspaceCoordinator.FindEditorContainingHost(
                [e1, e2],
                h2,
                (e, h) => ContainsHost(e.Archive, h),
                (e, id) => e.Archive.ContainsAsset(id));

            Assert.Same(e2, found);
        }
        finally
        {
            a1.Dispose();
            a2.Dispose();
        }
    }

    [Fact]
    public void SetSelectedAssetIdsAndHosts_PartitionsAcrossEditorsAndRespectsClearIfEmpty()
    {
        var a1 = CreateArchive();
        var a2 = CreateArchive();
        try
        {
            AssetHost h1 = AddTestHost(a1, "h1");
            AssetHost h2 = AddTestHost(a2, "h2");
            var e1 = new FakeEditor("e1", a1);
            var e2 = new FakeEditor("e2", a2);
            e2.Selected.Add(h2);

            ArchiveWorkspaceCoordinator.SetSelectedAssetIds(
                [e1, e2],
                [h1.AssetID],
                clearIfEmpty: false,
                e => e.Archive != null,
                (e, id) => e.Archive.TryGetHost(id, out var h) ? h : null,
                (e, hosts, clear) =>
                {
                    if (hosts.Count > 0 || clear)
                    {
                        e.Selected.Clear();
                        e.Selected.AddRange(hosts);
                    }
                });

            Assert.Equal([h1], e1.Selected);
            Assert.Equal([h2], e2.Selected);

            ArchiveWorkspaceCoordinator.SetSelectedHosts(
                [e1, e2],
                [h1],
                clearIfEmpty: true,
                e => e.Archive != null,
                (e, h) => ContainsHost(e.Archive, h),
                (e, hosts, clear) =>
                {
                    if (hosts.Count > 0 || clear)
                    {
                        e.Selected.Clear();
                        e.Selected.AddRange(hosts);
                    }
                });

            Assert.Equal([h1], e1.Selected);
            Assert.Empty(e2.Selected);
            Assert.Equal(1, ArchiveWorkspaceCoordinator.GetNumberOfSelectedAssets([e1, e2], e => e.Selected));
        }
        finally
        {
            a1.Dispose();
            a2.Dispose();
        }
    }

    [Fact]
    public void TryWriteClipboardPayload_AndPasteToTargetEditor_HandleEmptyErrorAndNoTarget()
    {
        Assert.True(ArchiveWorkspaceMutationCoordinator.TryWriteClipboardPayload([], out string emptyErr, _ => throw new InvalidOperationException("should not write")));
        Assert.Null(emptyErr);

        string written = null;
        var record = new AssetRecord("clip_mrkr", new AssetKind(AssetType.Marker), AssetFlags.None, [1, 2, 3, 4], GameVersion.BFBB, Platform.GameCube);
        var clip = new AssetClipboard(record, null, null, GameVersion.BFBB);
        Assert.True(ArchiveWorkspaceMutationCoordinator.TryWriteClipboardPayload([clip], out string okErr, s => written = s));
        Assert.Null(okErr);
        Assert.NotNull(written);

        Assert.False(ArchiveWorkspaceMutationCoordinator.TryWriteClipboardPayload(
            [clip],
            out string failErr,
            _ => throw new InvalidOperationException("clipboard locked")));
        Assert.Contains("clipboard locked", failErr);

        bool warned = false;
        Assert.False(ArchiveWorkspaceMutationCoordinator.PasteToTargetEditor<FakeEditor>(
            () => null, _ => { }, () => warned = true));
        Assert.True(warned);

        var editor = new FakeEditor("e");
        Assert.True(ArchiveWorkspaceMutationCoordinator.PasteToTargetEditor(
            () => editor, e => e.PasteCount++, () => { }));
        Assert.Equal(1, editor.PasteCount);
    }

    [Fact]
    public void DeleteHosts_GroupsByArchiveAndWrapsEachInTransaction()
    {
        var a1 = CreateArchive();
        var a2 = CreateArchive();
        try
        {
            AssetHost h1 = AddTestHost(a1, "h1");
            AssetHost h2 = AddTestHost(a1, "h2");
            AssetHost h3 = AddTestHost(a2, "h3");
            var e1 = new FakeEditor("e1", a1);
            var e2 = new FakeEditor("e2", a2);

            ArchiveWorkspaceMutationCoordinator.DeleteHosts(
                [h1, h3, h2, h1],
                h => ContainsHost(a1, h) ? e1 : e2,
                e => { e.TransactionCount++; return new TrackingScope(() => { }); },
                (e, ids) => e.RemovedBatches.Add(ids));

            Assert.Equal(1, e1.TransactionCount);
            Assert.Equal(1, e2.TransactionCount);
            Assert.Equal([h1.AssetID, h2.AssetID], e1.RemovedBatches.Single());
            Assert.Equal([h3.AssetID], e2.RemovedBatches.Single());
        }
        finally
        {
            a1.Dispose();
            a2.Dispose();
        }
    }

    [Fact]
    public void DropSelectedAssets_DisposesAllPropertyChangeBatchesEvenOnException()
    {
        var a1 = CreateArchive();
        var a2 = CreateArchive();
        try
        {
            AssetHost h1 = AddTestHost(a1, "h1");
            var e1 = new FakeEditor("e1", a1);
            var e2 = new FakeEditor("e2", a2);
            e1.Selected.Add(h1);

            bool invalidated = false;
            ArchiveWorkspaceMutationCoordinator.DropSelectedAssets(
                [e1, e2],
                e => { e.PropertyBatchCount++; return new TrackingScope(() => e.PropertyBatchDisposedCount++); },
                e => e.Selected,
                _ => { },
                () => invalidated = true);

            Assert.True(invalidated);
            Assert.Equal(1, e1.PropertyBatchCount);
            Assert.Equal(1, e1.PropertyBatchDisposedCount);
            Assert.Equal(1, e2.PropertyBatchDisposedCount);

            Assert.Throws<InvalidOperationException>((Action)(() =>
                ArchiveWorkspaceMutationCoordinator.DropSelectedAssets(
                    [e1, e2],
                    e => { e.PropertyBatchCount++; return new TrackingScope(() => e.PropertyBatchDisposedCount++); },
                    e => e.Selected,
                    _ => throw new InvalidOperationException("drop fail"))));

            Assert.Equal(2, e1.PropertyBatchDisposedCount);
            Assert.Equal(2, e2.PropertyBatchDisposedCount);
        }
        finally
        {
            a1.Dispose();
            a2.Dispose();
        }
    }

    [Fact]
    public void ToggleHideSelectedHosts_AndPruneClosedEditorHiddenHosts_TracksHideUnhideCycle()
    {
        var a1 = CreateArchive();
        var a2 = CreateArchive();
        try
        {
            AssetHost h1 = AddTestHost(a1, "h1");
            AssetHost h2 = AddTestHost(a2, "h2");
            var e1 = new FakeEditor("e1", a1);
            var e2 = new FakeEditor("e2", a2);
            e1.Selected.Add(h1);
            e2.Selected.Add(h2);

            var visibility = new ArchiveWorkspaceVisibilityCoordinator();
            visibility.ToggleHideSelectedHosts(
                [e1, e2],
                e => e.Selected,
                (e, h) => ContainsHost(e.Archive, h),
                (e, hosts) => { foreach (var h in hosts.Where(h => ContainsHost(e.Archive, h))) e.Hidden.Add(h); e.Selected.Clear(); },
                (e, hosts) => { foreach (var h in hosts) e.Hidden.Remove(h); },
                (e, hosts) => { e.Selected.Clear(); e.Selected.AddRange(hosts); });

            Assert.True(visibility.HasLatestHiddenHosts);
            Assert.Contains(h1, e1.Hidden);
            Assert.Contains(h2, e2.Hidden);

            // Closing e2 prunes h2 so unhiding only restores h1
            visibility.PruneClosedEditorHiddenHosts([e1], e2, (e, h) => ContainsHost(e.Archive, h));
            Assert.True(visibility.HasLatestHiddenHosts);

            visibility.ToggleHideSelectedHosts(
                [e1],
                e => e.Selected,
                (e, h) => ContainsHost(e.Archive, h),
                (e, hosts) => { foreach (var h in hosts) e.Hidden.Add(h); },
                (e, hosts) => { foreach (var h in hosts) e.Hidden.Remove(h); },
                (e, hosts) => { e.Selected.Clear(); e.Selected.AddRange(hosts); });

            Assert.False(visibility.HasLatestHiddenHosts);
            Assert.Empty(e1.Hidden);
            Assert.Equal([h1], e1.Selected);
        }
        finally
        {
            a1.Dispose();
            a2.Dispose();
        }
    }

    [Fact]
    public void OpenHeaderEditor_UnhideAllAndPlaceTemplatesAt_WorkAcrossWorkspace()
    {
        var a1 = CreateArchive();
        var a2 = CreateArchive();
        try
        {
            AssetHost h1 = AddTestHost(a1, "h1");
            var e1 = new FakeEditor("e1", a1, targeted: true);
            var e2 = new FakeEditor("e2", a2);
            e1.Selected.Add(h1);

            Assert.True(ArchiveWorkspaceMutationCoordinator.OpenHeaderEditor(
                [e1, e2], e => e.Selected.Count > 0, e => e.Selected, (e, _) => e.HeaderEdits++));
            Assert.Equal(1, e1.HeaderEdits);

            Assert.True(ArchiveWorkspaceVisibilityCoordinator.UnhideAllAssets([e1, e2], e => e.Archive != null, e => ReferenceEquals(e, e2)));

            bool e2Cleared = false;
            bool placed = ArchiveWorkspaceMutationCoordinator.PlaceTemplatesAt(
                [e1, e2],
                AssetTemplate.Marker,
                [new Vector3(1, 2, 3)],
                () => e1,
                () => { },
                (_, _, _) => [h1],
                e => e.Archive != null,
                e => { if (ReferenceEquals(e, e2)) e2Cleared = true; });

            Assert.True(placed);
            Assert.True(e2Cleared);
        }
        finally
        {
            a1.Dispose();
            a2.Dispose();
        }
    }

    private sealed class TrackingScope(Action onDispose) : IDisposable
    {
        public void Dispose() => onDispose();
    }
}
