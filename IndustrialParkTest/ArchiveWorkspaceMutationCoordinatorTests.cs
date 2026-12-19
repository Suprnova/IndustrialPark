using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace IndustrialParkTest;

public class ArchiveWorkspaceMutationCoordinatorTests
{
    private static Archive CreateArchive() =>
        new(Platform.GameCube, GameVersion.BFBB, DateTime.UtcNow, "", true, false);

    private static AssetHost AddTestHost(Archive archive, string name)
    {
        int layer = archive.LayerCount > 0 ? 0 : archive.AddLayer(LayerType.Default);
        var record = new AssetRecord(name, new AssetKind(AssetType.Marker), AssetFlags.None, [1, 2, 3, 4], archive.Game, archive.Platform);
        return archive.ImportAssetHosts([record], layer, overwrite: true)[0];
    }

    private sealed class FakeEditor(Archive archive = null, bool isBusy = false)
    {
        public Archive Archive { get; } = archive;
        public bool IsBusy { get; set; } = isBusy;
        public List<AssetHost> Selected { get; } = [];
        public List<IReadOnlyList<uint>> DeletedBatches { get; } = [];
        public int TransactionCount { get; set; }
        public int PasteCount { get; set; }
        public int ClearSelectionCount { get; set; }
        public List<AssetHost> EditedHeaders { get; } = [];
    }

    private sealed class ActionDisposable(Action onDispose) : IDisposable
    {
        public void Dispose() => onDispose();
    }

    [Fact]
    public void BuildClipboardForHosts_SkipsNullAndUnresolvedHosts()
    {
        var archive = CreateArchive();
        try
        {
            AssetHost h1 = AddTestHost(archive, "CLIP_1");
            AssetHost unresolved = AssetHost.FromEvilHop(
                new EvilHop.Assets.MarkerAsset { Name = "CLIP_ORPHAN" },
                GameVersion.BFBB,
                Platform.GameCube);

            List<AssetClipboard> clipboard = ArchiveWorkspaceMutationCoordinator.BuildClipboardForHosts(
                [null, h1, unresolved],
                host => ReferenceEquals(host, h1) ? archive : null,
                a => a.Platform,
                a => a.GetSoundData);

            AssetClipboard entry = Assert.Single(clipboard);
            Assert.Equal(h1.AssetID, entry.AHDR.assetID);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void TryWriteClipboardPayload_AndPasteToTargetEditor_HandleSuccessAndBusyTarget()
    {
        var record = new AssetRecord("CLIP_WRITE", new AssetKind(AssetType.Marker), AssetFlags.None, [1, 2, 3, 4], GameVersion.BFBB, Platform.GameCube);
        var clip = new AssetClipboard(record, null, null, GameVersion.BFBB);

        string payload = null;
        Assert.True(ArchiveWorkspaceMutationCoordinator.TryWriteClipboardPayload([clip], out string err, text => payload = text));
        Assert.Null(err);
        Assert.Contains("CLIP_WRITE", payload);

        var busy = new FakeEditor(isBusy: true);
        bool warned = false;
        Assert.False(ArchiveWorkspaceMutationCoordinator.PasteToTargetEditor(() => busy, e => e.PasteCount++, () => warned = true, e => e.IsBusy));
        Assert.False(warned);
        Assert.Equal(0, busy.PasteCount);

        var idle = new FakeEditor();
        Assert.True(ArchiveWorkspaceMutationCoordinator.PasteToTargetEditor(() => idle, e => e.PasteCount++, () => warned = true, e => e.IsBusy));
        Assert.Equal(1, idle.PasteCount);
    }

    [Fact]
    public void OpenHeaderEditor_SelectsFirstIdleEditorWithSelectedHost()
    {
        var archive = CreateArchive();
        try
        {
            AssetHost h1 = AddTestHost(archive, "HDR_1");
            AssetHost h2 = AddTestHost(archive, "HDR_2");
            var busy = new FakeEditor(archive, isBusy: true);
            busy.Selected.Add(h1);
            var idle = new FakeEditor(archive, isBusy: false);
            idle.Selected.Add(h2);

            bool opened = ArchiveWorkspaceMutationCoordinator.OpenHeaderEditor(
                [busy, idle],
                e => e.Selected.Count > 0,
                e => e.Selected,
                (e, host) => e.EditedHeaders.Add(host),
                e => e.IsBusy);

            Assert.True(opened);
            Assert.Empty(busy.EditedHeaders);
            Assert.Same(h2, Assert.Single(idle.EditedHeaders));
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void DeleteHosts_DeduplicatesIdsPerArchiveAndSkipsBusyEditors()
    {
        var a1 = CreateArchive();
        var a2 = CreateArchive();
        try
        {
            AssetHost h1 = AddTestHost(a1, "DEL_1");
            AssetHost h2 = AddTestHost(a1, "DEL_2");
            AssetHost h3 = AddTestHost(a2, "DEL_3");
            var e1 = new FakeEditor(a1, isBusy: false);
            var e2 = new FakeEditor(a2, isBusy: true);

            ArchiveWorkspaceMutationCoordinator.DeleteHosts(
                [null, h1, h3, h2, h1],
                host => ReferenceEquals(host, h3) ? e2 : e1,
                e => { e.TransactionCount++; return new ActionDisposable(() => { }); },
                (e, ids) => e.DeletedBatches.Add(ids),
                e => e.IsBusy);

            Assert.Equal(1, e1.TransactionCount);
            Assert.Equal(0, e2.TransactionCount);
            Assert.Equal([h1.AssetID, h2.AssetID], Assert.Single(e1.DeletedBatches));
            Assert.Empty(e2.DeletedBatches);
        }
        finally
        {
            a1.Dispose();
            a2.Dispose();
        }
    }

    [Fact]
    public void DropSelectedAssets_DisposesInReverseOrderAndAggregatesMultipleDisposeFailures()
    {
        var e1 = new FakeEditor();
        var e2 = new FakeEditor();
        var disposeOrder = new List<string>();

        ArchiveWorkspaceMutationCoordinator.DropSelectedAssets(
            [e1, e2],
            e => new ActionDisposable(() => disposeOrder.Add(ReferenceEquals(e, e1) ? "e1" : "e2")),
            e => e.Selected,
            _ => { });

        Assert.Equal(["e2", "e1"], disposeOrder);

        var agg = Assert.Throws<AggregateException>((Action)(() =>
            ArchiveWorkspaceMutationCoordinator.DropSelectedAssets(
                [e1, e2],
                e => new ActionDisposable(() => throw new InvalidOperationException(ReferenceEquals(e, e1) ? "err1" : "err2")),
                e => e.Selected,
                _ => { })));

        Assert.Equal(2, agg.InnerExceptions.Count);
    }

    [Fact]
    public void PlaceTemplatesAt_ValidatesInputsAndClearsOnlyNonTargetIdleEditors()
    {
        var a1 = CreateArchive();
        var a2 = CreateArchive();
        var a3 = CreateArchive();
        try
        {
            AssetHost placedHost = AddTestHost(a1, "PLACED_MRKR");
            var target = new FakeEditor(a1);
            var otherIdle = new FakeEditor(a2);
            var otherBusy = new FakeEditor(a3, isBusy: true);

            Assert.False(ArchiveWorkspaceMutationCoordinator.PlaceTemplatesAt(
                [target], AssetTemplate.Null, [Vector3.Zero], () => target, () => { },
                (_, _, _) => [placedHost], e => e.Archive != null, e => e.ClearSelectionCount++));

            Assert.False(ArchiveWorkspaceMutationCoordinator.PlaceTemplatesAt(
                [target], AssetTemplate.Marker, [], () => target, () => { },
                (_, _, _) => [placedHost], e => e.Archive != null, e => e.ClearSelectionCount++));

            bool placed = ArchiveWorkspaceMutationCoordinator.PlaceTemplatesAt(
                [target, otherIdle, otherBusy],
                AssetTemplate.Marker,
                [new Vector3(1, 2, 3)],
                () => target,
                () => { },
                (_, _, _) => [placedHost],
                e => e.Archive != null,
                e => e.ClearSelectionCount++,
                e => e.IsBusy);

            Assert.True(placed);
            Assert.Equal(0, target.ClearSelectionCount);
            Assert.Equal(1, otherIdle.ClearSelectionCount);
            Assert.Equal(0, otherBusy.ClearSelectionCount);
        }
        finally
        {
            a1.Dispose();
            a2.Dispose();
            a3.Dispose();
        }
    }
}
