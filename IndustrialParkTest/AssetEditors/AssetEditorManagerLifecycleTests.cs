using EvilHop.Assets;
using EvilHop.Common;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit;
using IndustrialPark.AssetEditors;
using IndustrialPark.MainWindow;
using IndustrialPark.MainWindow.Other;

namespace IndustrialParkTest.AssetEditors;

[Collection("Asset reference display")]
public class AssetEditorManagerLifecycleTests
{
    private sealed class FakeSingleEditor(Archive archive, uint assetID, bool isAlive = true)
    {
        public Archive Archive { get; } = archive;
        public uint AssetID { get; } = assetID;
        public bool IsAlive { get; set; } = isAlive;
        public AssetHost ReboundHost { get; private set; }
        public int RebindCount { get; private set; }

        public void SetHost(AssetHost host)
        {
            ReboundHost = host;
            RebindCount++;
        }
    }

    private sealed class FakeMultiEditor(bool isAlive = true, Func<Archive, AssetHost, bool> onRebind = null)
    {
        public bool IsAlive { get; set; } = isAlive;
        public int RebindAttempts { get; private set; }
        public AssetHost LastReboundHost { get; private set; }

        public bool TryRebind(Archive archive, AssetHost host)
        {
            RebindAttempts++;
            bool result = onRebind?.Invoke(archive, host) ?? false;
            if (result)
                LastReboundHost = host;
            return result;
        }
    }

    private sealed class FakeCloseableMultiEditor(string name, bool isMatch, bool isAlive = true)
    {
        public string Name { get; } = name;
        public bool IsMatch { get; } = isMatch;
        public bool IsAlive { get; set; } = isAlive;
        public int CloseCount { get; private set; }

        public void Close()
        {
            CloseCount++;
            IsAlive = false;
        }
    }

    private static Archive CreateArchive(string name) =>
        new(Platform.GameCube, GameVersion.BFBB, DateTime.UnixEpoch, name, false, false, false);

    private static AssetHost CreateEvilTextHost(uint id, string name) =>
        AssetHost.FromEvilHop(
            new TextAsset { Id = new AssetId(id), Name = name, Text = name },
            GameVersion.BFBB,
            Platform.GameCube);

    #region AssetDataSwapRebinder

    [Fact]
    public void AssetDataSwapRebinder_TracksActiveSwap_AndRestoresNestedSwaps()
    {
        var rebinder = new AssetDataSwapRebinder();
        var archiveA = CreateArchive("swap_archive_a");
        var archiveB = CreateArchive("swap_archive_b");
        var hostA = CreateEvilTextHost(0x91000001u, "SWAP_A");
        var hostB = CreateEvilTextHost(0x91000002u, "SWAP_B");
        var legacyA = new DynaEnemyIN2Rat("LEGACY_SWAP_A", SharpDX.Vector3.Zero);
        legacyA.assetID = hostA.AssetID;

        Assert.False(rebinder.IsAssetDataSwap(archiveA, hostA));
        Assert.False(rebinder.IsAssetDataSwap(archiveA, legacyA));
        Assert.False(rebinder.IsAssetDataSwap(archiveA, (IndustrialPark.Assets.Asset)null));
        Assert.False(rebinder.IsAssetDataSwap(archiveA, (AssetHost)null));

        rebinder.ExecuteSwap(archiveA, hostA.AssetID, () =>
        {
            Assert.True(rebinder.IsAssetDataSwap(archiveA, hostA));
            Assert.True(rebinder.IsAssetDataSwap(archiveA, legacyA));
            Assert.False(rebinder.IsAssetDataSwap(archiveB, hostA));
            Assert.False(rebinder.IsAssetDataSwap(archiveA, hostB));

            // Nested swap temporarily switches active archive + assetID, then restores outer state.
            rebinder.ExecuteSwap(archiveB, hostB.AssetID, () =>
            {
                Assert.True(rebinder.IsAssetDataSwap(archiveB, hostB));
                Assert.False(rebinder.IsAssetDataSwap(archiveA, hostA));
            });

            Assert.True(rebinder.IsAssetDataSwap(archiveA, hostA));
            Assert.False(rebinder.IsAssetDataSwap(archiveB, hostB));
        });

        Assert.False(rebinder.IsAssetDataSwap(archiveA, hostA));
        Assert.False(rebinder.IsAssetDataSwap(archiveB, hostB));
    }

    [Fact]
    public void AssetDataSwapRebinder_RestoresPriorStateOnExceptionRollback()
    {
        var rebinder = new AssetDataSwapRebinder();
        var archiveA = CreateArchive("rollback_archive_a");
        var archiveB = CreateArchive("rollback_archive_b");
        var hostA = CreateEvilTextHost(0x91000011u, "ROLLBACK_A");
        var hostB = CreateEvilTextHost(0x91000012u, "ROLLBACK_B");

        // Top-level exception clears state cleanly.
        Assert.Throws<InvalidOperationException>((Action)(() =>
            rebinder.ExecuteSwap(archiveA, hostA.AssetID, () =>
            {
                Assert.True(rebinder.IsAssetDataSwap(archiveA, hostA));
                throw new InvalidOperationException("Simulated top-level swap failure.");
            })));
        Assert.False(rebinder.IsAssetDataSwap(archiveA, hostA));

        // Nested exception restores outer swap state, then outer finally clears everything.
        rebinder.ExecuteSwap(archiveA, hostA.AssetID, () =>
        {
            Assert.Throws<InvalidOperationException>((Action)(() =>
                rebinder.ExecuteSwap(archiveB, hostB.AssetID, () =>
                {
                    Assert.True(rebinder.IsAssetDataSwap(archiveB, hostB));
                    throw new InvalidOperationException("Simulated nested swap failure.");
                })));

            Assert.True(rebinder.IsAssetDataSwap(archiveA, hostA));
            Assert.False(rebinder.IsAssetDataSwap(archiveB, hostB));
        });

        Assert.False(rebinder.IsAssetDataSwap(archiveA, hostA));
        Assert.False(rebinder.IsAssetDataSwap(archiveB, hostB));
    }

    [Fact]
    public void AssetDataSwapRebinder_TryRebind_RebindsLiveSingleAndMultiEditorsAndPrunesDead()
    {
        var rebinder = new AssetDataSwapRebinder();
        var archive = CreateArchive("rebind_archive");
        var otherArchive = CreateArchive("other_archive");
        var host = CreateEvilTextHost(0x91000021u, "REBIND_TARGET");

        var deadSingle = new FakeSingleEditor(archive, host.AssetID, isAlive: false);
        var otherArchiveSingle = new FakeSingleEditor(otherArchive, host.AssetID, isAlive: true);
        var liveSingle = new FakeSingleEditor(archive, host.AssetID, isAlive: true);
        var singleEditors = new List<FakeSingleEditor> { deadSingle, otherArchiveSingle, liveSingle };

        var deadMulti = new FakeMultiEditor(isAlive: false, onRebind: (_, _) => true);
        var nonMatchingMulti = new FakeMultiEditor(isAlive: true, onRebind: (_, _) => false);
        var matchingMulti = new FakeMultiEditor(isAlive: true, onRebind: (a, h) => ReferenceEquals(a, archive) && h.AssetID == host.AssetID);
        var multiEditors = new List<FakeMultiEditor> { deadMulti, nonMatchingMulti, matchingMulti };

        // Outside an active swap, TryRebind returns false without touching editors.
        bool outsideResult = rebinder.TryRebind(
            archive,
            host,
            singleEditors,
            e => e.IsAlive,
            (e, a, id) => ReferenceEquals(e.Archive, a) && e.AssetID == id,
            (e, h) => e.SetHost(h),
            multiEditors,
            m => m.IsAlive,
            (m, a, h) => m.TryRebind(a, h));
        Assert.False(outsideResult);
        Assert.Equal(0, liveSingle.RebindCount);
        Assert.Equal(0, matchingMulti.RebindAttempts);

        // Inside an active swap, TryRebind prunes dead editors and rebinds live matching single + multi editors.
        bool insideResult = false;
        rebinder.ExecuteSwap(archive, host.AssetID, () =>
        {
            insideResult = rebinder.TryRebind(
                archive,
                host,
                singleEditors,
                e => e.IsAlive,
                (e, a, id) => ReferenceEquals(e.Archive, a) && e.AssetID == id,
                (e, h) => e.SetHost(h),
                multiEditors,
                m => m.IsAlive,
                (m, a, h) => m.TryRebind(a, h));
        });

        Assert.True(insideResult);
        Assert.DoesNotContain(deadSingle, singleEditors);
        Assert.Equal(0, otherArchiveSingle.RebindCount);
        Assert.Equal(1, liveSingle.RebindCount);
        Assert.Same(host, liveSingle.ReboundHost);

        Assert.DoesNotContain(deadMulti, multiEditors);
        Assert.Equal(1, nonMatchingMulti.RebindAttempts);
        Assert.Null(nonMatchingMulti.LastReboundHost);
        Assert.Equal(1, matchingMulti.RebindAttempts);
        Assert.Same(host, matchingMulti.LastReboundHost);
    }

    [Fact]
    public void AssetEditorManager_SetAssetData_DelegatesSwapTrackingAndRestoresAfterwards()
    {
        var archive = CreateArchive("manager_swap_archive");
        var textHost = CreateEvilTextHost(0x91000031u, "MANAGER_SWAP_TEXT");
        archive.AddNewAssetHost(textHost, 0);

        var manager = new AssetEditorManager();
        bool sawActiveSwapDuringReplacement = false;
        archive.Subscriber.SubscribeToHostAdded(addedHost =>
        {
            if (addedHost.AssetID == textHost.AssetID)
                sawActiveSwapDuringReplacement = manager.IsAssetDataSwap(archive, addedHost);
        });

        byte[] payload = textHost.ToAssetRecord().Data;
        manager.SetAssetData(archive, textHost.AssetID, payload, archive.Game, archive.Platform);

        Assert.True(sawActiveSwapDuringReplacement);
        Assert.False(manager.IsAssetDataSwap(archive, textHost));
        Assert.False(manager.TryRebindAssetEditor(archive, (IndustrialPark.Assets.Asset)null));
        Assert.False(manager.TryRebindAssetEditor(archive, textHost));
    }

    #endregion

    #region AssetEditorWindowHelper placement, close deduplication, and owner guard

    [Theory]
    [InlineData(500, 400, 200, 100, 400, 350)]
    [InlineData(50, 40, 200, 100, 0, 0)]
    [InlineData(50, 400, 200, 100, 0, 350)]
    [InlineData(500, 20, 200, 100, 400, 0)]
    [InlineData(-100, -50, 200, 100, 0, 0)]
    [InlineData(0, 0, 0, 0, 0, 0)]
    [InlineData(101, 201, 51, 51, 76, 176)]
    public void ComputeClampedCenteredLocation_CentersAndClampsNegativeCoordinatesToZero(
        int anchorX,
        int anchorY,
        int width,
        int height,
        int expectedX,
        int expectedY)
    {
        Point actual = AssetEditorWindowHelper.ComputeClampedCenteredLocation(
            new Point(anchorX, anchorY),
            new Size(width, height));

        Assert.Equal(new Point(expectedX, expectedY), actual);
    }

    [Fact]
    public void CloseAndRemoveMatching_ClosesAndRemovesMatchingLiveEditorsAndPrunesDead()
    {
        var deadMatch = new FakeCloseableMultiEditor("dead", isMatch: true, isAlive: false);
        var liveMatchA = new FakeCloseableMultiEditor("A", isMatch: true, isAlive: true);
        var liveOther = new FakeCloseableMultiEditor("other", isMatch: false, isAlive: true);
        var liveMatchB = new FakeCloseableMultiEditor("B", isMatch: true, isAlive: true);

        var editors = new List<FakeCloseableMultiEditor> { deadMatch, liveMatchA, liveOther, liveMatchB };

        int closedCount = AssetEditorWindowHelper.CloseAndRemoveMatching(
            editors,
            e => e.IsAlive,
            e => e.IsMatch,
            e => e.Close());

        Assert.Equal(2, closedCount);
        Assert.Equal(0, deadMatch.CloseCount);
        Assert.Equal(1, liveMatchA.CloseCount);
        Assert.Equal(1, liveMatchB.CloseCount);
        Assert.Equal(0, liveOther.CloseCount);

        var remaining = Assert.Single(editors);
        Assert.Same(liveOther, remaining);
    }

    [Theory]
    [InlineData(false, false, MultiEditorShowAction.ShowUnowned)]
    [InlineData(false, true, MultiEditorShowAction.ShowUnowned)]
    [InlineData(true, true, MultiEditorShowAction.ShowOwned)]
    [InlineData(true, false, MultiEditorShowAction.Abort)]
    public void EvaluateMultiEditorShowAction_CoversAllOwnerStateCombinations(
        bool hasMainForm,
        bool isMainFormLive,
        MultiEditorShowAction expected)
    {
        var actual = AssetEditorWindowHelper.EvaluateMultiEditorShowAction(hasMainForm, isMainFormLive);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void EvaluateMultiEditorShowAction_MainFormOverload_HandlesNullLiveAndShuttingDownMainForm()
    {
        Assert.Equal(MultiEditorShowAction.ShowUnowned, AssetEditorWindowHelper.EvaluateMultiEditorShowAction(null));

        var mainForm = (MainForm)RuntimeHelpers.GetUninitializedObject(typeof(MainForm));
        using var coordinator = new MainFormAsyncLifecycleCoordinator();
        typeof(MainForm).GetField("lifecycleCoordinator", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(mainForm, coordinator);

        Assert.Equal(MultiEditorShowAction.ShowOwned, AssetEditorWindowHelper.EvaluateMultiEditorShowAction(mainForm));

        coordinator.CancelShutdown();
        Assert.Equal(MultiEditorShowAction.Abort, AssetEditorWindowHelper.EvaluateMultiEditorShowAction(mainForm));
    }

    [Fact]
    public void OpenMultiAssetEditor_AbortsCleanlyWhenMainFormIsClosingOrShuttingDown()
    {
        var previousMainForm = Program.MainForm;
        var previousArchiveManager = Program.ArchiveManager;
        try
        {
            var manager = new AssetEditorManager();
            var multiEditorsField = typeof(AssetEditorManager).GetField("multiInternalEditors", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(multiEditorsField);
            var multiEditors = (List<InternalMultiAssetEditor>)multiEditorsField.GetValue(manager);
            Assert.NotNull(multiEditors);

            var shuttingDownMainForm = (MainForm)RuntimeHelpers.GetUninitializedObject(typeof(MainForm));
            using var coordinator = new MainFormAsyncLifecycleCoordinator();
            typeof(MainForm).GetField("lifecycleCoordinator", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(shuttingDownMainForm, coordinator);
            coordinator.CancelShutdown();

            Program.MainForm = shuttingDownMainForm;
            Program.ArchiveManager = new ArchiveEditorManager();

            var host1 = CreateEvilTextHost(0x91000041u, "MULTI_GUARD_1");
            var host2 = CreateEvilTextHost(0x91000042u, "MULTI_GUARD_2");

            Assert.Null(Record.Exception(() => manager.OpenMultiAssetEditor([host1, host2], new Point(100, 100))));
            Assert.Empty(multiEditors);
        }
        finally
        {
            Program.MainForm = previousMainForm;
            Program.ArchiveManager = previousArchiveManager;
        }
    }

    #endregion
}
