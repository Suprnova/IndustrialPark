using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using IndustrialPark.ArchiveEditors.Other;

namespace IndustrialParkTest.Archives;

public class ArchiveWorkspaceVisibilityCoordinatorTests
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

    private sealed class FakeEditor(Archive archive, bool isBusy = false)
    {
        public Archive Archive { get; } = archive;
        public bool IsBusy { get; set; } = isBusy;
        public List<AssetHost> Selected { get; } = [];
        public HashSet<AssetHost> Hidden { get; } = [];
        public int UnhideAllCalls { get; set; }
        public bool UnhideAllResult { get; set; } = true;
    }

    [Fact]
    public void ToggleHideSelectedHosts_HidesThenUnhidesAndResetsHasLatestHiddenHosts()
    {
        var archive = CreateArchive();
        try
        {
            AssetHost host = AddTestHost(archive, "VIS_MRKR_1");
            var editor = new FakeEditor(archive);
            editor.Selected.Add(host);

            var coordinator = new ArchiveWorkspaceVisibilityCoordinator();
            Assert.False(coordinator.HasLatestHiddenHosts);

            coordinator.ToggleHideSelectedHosts(
                [editor],
                e => e.Selected,
                (e, h) => ContainsHost(e.Archive, h),
                (e, hosts) => { foreach (var h in hosts) e.Hidden.Add(h); e.Selected.Clear(); },
                (e, hosts) => { foreach (var h in hosts) e.Hidden.Remove(h); },
                (e, hosts) => { e.Selected.Clear(); e.Selected.AddRange(hosts); });

            Assert.True(coordinator.HasLatestHiddenHosts);
            Assert.True(host.IsInvisible);
            Assert.Contains(host, editor.Hidden);
            Assert.Empty(editor.Selected);

            coordinator.ToggleHideSelectedHosts(
                [editor],
                e => e.Selected,
                (e, h) => ContainsHost(e.Archive, h),
                (e, hosts) => { foreach (var h in hosts) e.Hidden.Add(h); },
                (e, hosts) => { foreach (var h in hosts) e.Hidden.Remove(h); },
                (e, hosts) => { e.Selected.Clear(); e.Selected.AddRange(hosts); });

            Assert.False(coordinator.HasLatestHiddenHosts);
            Assert.False(host.IsInvisible);
            Assert.Empty(editor.Hidden);
            Assert.Equal([host], editor.Selected);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void ToggleHideSelectedHosts_RetainsBusyEditorHiddenHostsUntilEditorBecomesIdle()
    {
        var a1 = CreateArchive();
        var a2 = CreateArchive();
        try
        {
            AssetHost h1 = AddTestHost(a1, "VIS_BUSY_1");
            AssetHost h2 = AddTestHost(a2, "VIS_IDLE_2");
            var e1 = new FakeEditor(a1);
            var e2 = new FakeEditor(a2);
            e1.Selected.Add(h1);
            e2.Selected.Add(h2);

            var coordinator = new ArchiveWorkspaceVisibilityCoordinator();
            coordinator.ToggleHideSelectedHosts(
                [e1, e2],
                e => e.Selected,
                (e, h) => ContainsHost(e.Archive, h),
                (e, hosts) => { foreach (var h in hosts.Where(x => ContainsHost(e.Archive, x))) e.Hidden.Add(h); e.Selected.Clear(); },
                (e, hosts) => { foreach (var h in hosts) e.Hidden.Remove(h); },
                (e, hosts) => { e.Selected.Clear(); e.Selected.AddRange(hosts); },
                e => e.IsBusy);

            Assert.True(coordinator.HasLatestHiddenHosts);
            e1.IsBusy = true;

            // Unhide while e1 is busy: only h2 is unhidden; h1 stays tracked
            coordinator.ToggleHideSelectedHosts(
                [e1, e2],
                e => e.Selected,
                (e, h) => ContainsHost(e.Archive, h),
                (e, hosts) => { foreach (var h in hosts) e.Hidden.Add(h); },
                (e, hosts) => { foreach (var h in hosts) e.Hidden.Remove(h); },
                (e, hosts) => { e.Selected.Clear(); e.Selected.AddRange(hosts); },
                e => e.IsBusy);

            Assert.True(coordinator.HasLatestHiddenHosts);
            Assert.True(h1.IsInvisible);
            Assert.False(h2.IsInvisible);
            Assert.Equal([h2], e2.Selected);

            // Once e1 is idle and e2 selection is cleared, unhiding restores h1 and clears state
            e2.Selected.Clear();
            e1.IsBusy = false;
            coordinator.ToggleHideSelectedHosts(
                [e1, e2],
                e => e.Selected,
                (e, h) => ContainsHost(e.Archive, h),
                (e, hosts) => { foreach (var h in hosts) e.Hidden.Add(h); },
                (e, hosts) => { foreach (var h in hosts) e.Hidden.Remove(h); },
                (e, hosts) => { e.Selected.Clear(); e.Selected.AddRange(hosts); },
                e => e.IsBusy);

            Assert.False(coordinator.HasLatestHiddenHosts);
            Assert.False(h1.IsInvisible);
            Assert.Equal([h1], e1.Selected);
        }
        finally
        {
            a1.Dispose();
            a2.Dispose();
        }
    }

    [Fact]
    public void PruneClosedEditorHiddenHosts_ClearsStateWhenLastEditorCloses()
    {
        var a1 = CreateArchive();
        var a2 = CreateArchive();
        try
        {
            AssetHost h1 = AddTestHost(a1, "PRUNE_1");
            AssetHost h2 = AddTestHost(a2, "PRUNE_2");
            var e1 = new FakeEditor(a1);
            var e2 = new FakeEditor(a2);
            e1.Selected.Add(h1);
            e2.Selected.Add(h2);

            var coordinator = new ArchiveWorkspaceVisibilityCoordinator();
            coordinator.ToggleHideSelectedHosts(
                [e1, e2],
                e => e.Selected,
                (e, h) => ContainsHost(e.Archive, h),
                (e, _) => e.Selected.Clear(),
                (_, _) => { },
                (_, _) => { });

            coordinator.PruneClosedEditorHiddenHosts([e1], e2, (e, h) => ContainsHost(e.Archive, h));
            Assert.True(coordinator.HasLatestHiddenHosts);

            coordinator.PruneClosedEditorHiddenHosts([], e1, (e, h) => ContainsHost(e.Archive, h));
            Assert.False(coordinator.HasLatestHiddenHosts);
        }
        finally
        {
            a1.Dispose();
            a2.Dispose();
        }
    }

    [Fact]
    public void UnhideAllAssets_SkipsNullBusyAndNoArchiveEditors()
    {
        var a1 = CreateArchive();
        var a2 = CreateArchive();
        try
        {
            var noArchive = new FakeEditor(null);
            var busy = new FakeEditor(a1, isBusy: true);
            var idle = new FakeEditor(a2, isBusy: false) { UnhideAllResult = true };

            Assert.False(ArchiveWorkspaceVisibilityCoordinator.UnhideAllAssets<FakeEditor>(
                null, e => e.Archive != null, e => { e.UnhideAllCalls++; return true; }));

            bool unhid = ArchiveWorkspaceVisibilityCoordinator.UnhideAllAssets(
                [null, noArchive, busy, idle],
                e => e.Archive != null,
                e => { e.UnhideAllCalls++; return e.UnhideAllResult; },
                e => e.IsBusy);

            Assert.True(unhid);
            Assert.Equal(0, noArchive.UnhideAllCalls);
            Assert.Equal(0, busy.UnhideAllCalls);
            Assert.Equal(1, idle.UnhideAllCalls);
        }
        finally
        {
            a1.Dispose();
            a2.Dispose();
        }
    }
}
