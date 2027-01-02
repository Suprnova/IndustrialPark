using EvilHop.Assets;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using Xunit;
using IndustrialPark.ArchiveEditors.Other;

namespace IndustrialParkTest.ArchiveEditors;

public class ArchiveAssetMutationCoordinatorTests
{
    private static Archive CreateArchive(bool autoLayers = true) =>
        new(Platform.GameCube, GameVersion.BFBB, DateTime.UtcNow, "", autoLayers, false);

    private static AssetHost AddMarkerHost(Archive archive, string name)
    {
        int layer = archive.LayerCount > 0 ? 0 : archive.AddLayer(LayerType.Default);
        var record = new AssetRecord(name, new AssetKind(AssetType.Marker), AssetFlags.None, [1, 2, 3, 4], archive.Game, archive.Platform);
        return archive.ImportAssetHosts([record], layer, overwrite: true)[0];
    }

    private sealed class ActionDisposable(Action onDispose) : IDisposable
    {
        public void Dispose() => onDispose();
    }

    [Fact]
    public void IsViewablePositionableHost_AndGetNextViewableHost_FilterAndCycle()
    {
        var marker1 = AssetHost.FromEvilHop(new MarkerAsset { Name = "MRKR_1" }, GameVersion.BFBB, Platform.GameCube);
        var marker2 = AssetHost.FromEvilHop(new MarkerAsset { Name = "MRKR_2" }, GameVersion.BFBB, Platform.GameCube);
        var sfx2d = AssetHost.FromEvilHop(new SoundFXAsset { Name = "SFX_2D", Positional = false }, GameVersion.BFBB, Platform.GameCube);
        var sfx3d = AssetHost.FromEvilHop(new SoundFXAsset { Name = "SFX_3D", Positional = true }, GameVersion.BFBB, Platform.GameCube);
        var timer = AssetHost.FromEvilHop(new TimerAsset { Name = "TIMR_1" }, GameVersion.BFBB, Platform.GameCube);

        Assert.False(ArchiveAssetMutationCoordinator.IsViewablePositionableHost(null));
        Assert.True(ArchiveAssetMutationCoordinator.IsViewablePositionableHost(marker1));
        Assert.True(ArchiveAssetMutationCoordinator.IsViewablePositionableHost(sfx3d));
        Assert.False(ArchiveAssetMutationCoordinator.IsViewablePositionableHost(sfx2d));
        Assert.False(ArchiveAssetMutationCoordinator.IsViewablePositionableHost(timer));

        int viewIndex = -1;
        AssetHost[] selection = [timer, marker1, sfx2d, marker2];
        Assert.Same(marker1, ArchiveAssetMutationCoordinator.GetNextViewableHost(selection, ref viewIndex));
        Assert.Same(marker2, ArchiveAssetMutationCoordinator.GetNextViewableHost(selection, ref viewIndex));
        Assert.Same(marker1, ArchiveAssetMutationCoordinator.GetNextViewableHost(selection, ref viewIndex));

        int emptyIndex = -1;
        Assert.Null(ArchiveAssetMutationCoordinator.GetNextViewableHost([timer, sfx2d], ref emptyIndex));
    }

    [Fact]
    public void CreateGroupHost_CreatesGroupContainingSelectedAssetIds()
    {
        var archive = CreateArchive();
        try
        {
            int layer = archive.AddLayer(LayerType.Default);
            AssetHost itemA = AddMarkerHost(archive, "GRP_ITEM_A");
            AssetHost itemB = AddMarkerHost(archive, "GRP_ITEM_B");

            AssetHost groupHost = ArchiveAssetMutationCoordinator.CreateGroupHost(archive, layer, [itemA.AssetID, itemB.AssetID]);

            Assert.NotNull(groupHost);
            Assert.Equal(AssetType.Group, groupHost.AssetType);
            Assert.True(archive.ContainsAsset(groupHost.AssetID));
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void TryAddMultipleAssetHosts_AbortsWhenNotConfirmedAndBatchesWhenConfirmed()
    {
        var archive = CreateArchive();
        try
        {
            int layer = archive.AddLayer(LayerType.Default);
            AssetHost h1 = AssetHost.FromEvilHop(new MarkerAsset { Name = "ADD_MULTI_1" }, GameVersion.BFBB, Platform.GameCube);

            int batchCount = 0;
            int txCount = 0;
            bool aborted = ArchiveAssetMutationCoordinator.TryAddMultipleAssetHosts(
                archive,
                [h1],
                layer,
                replaceExisting: false,
                confirmAssetTypes: _ => false,
                beginMutationBatch: () => { batchCount++; return new ActionDisposable(() => { }); },
                beginTransactionScope: () => { txCount++; return new ActionDisposable(() => { }); },
                onHostsAdded: _ => { },
                out List<AssetHost> abortedHosts);

            Assert.False(aborted);
            Assert.Null(abortedHosts);
            Assert.Equal(0, batchCount);
            Assert.Equal(0, txCount);

            List<AssetHost> callbackHosts = null;
            bool added = ArchiveAssetMutationCoordinator.TryAddMultipleAssetHosts(
                archive,
                [h1],
                layer,
                replaceExisting: false,
                confirmAssetTypes: _ => true,
                beginMutationBatch: () => { batchCount++; return new ActionDisposable(() => { }); },
                beginTransactionScope: () => { txCount++; return new ActionDisposable(() => { }); },
                onHostsAdded: hosts => callbackHosts = hosts,
                out List<AssetHost> addedHosts);

            Assert.True(added);
            Assert.Equal(1, batchCount);
            Assert.Equal(1, txCount);
            Assert.Single(addedHosts);
            Assert.Same(addedHosts, callbackHosts);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void TryRemoveAssetHosts_ManagesTextureBatchLifecycleSafely()
    {
        int beginCalls = 0;
        int endCalls = 0;
        int removeCalls = 0;

        // Null / empty inputs are no-ops
        Assert.False(ArchiveAssetMutationCoordinator.TryRemoveAssetHosts(
            null, _ => removeCalls++, out var nullRemoved, () => beginCalls++, () => endCalls++));
        Assert.Null(nullRemoved);

        Assert.False(ArchiveAssetMutationCoordinator.TryRemoveAssetHosts(
            [], _ => removeCalls++, out var emptyRemoved, () => beginCalls++, () => endCalls++));
        Assert.Null(emptyRemoved);
        Assert.Equal(0, beginCalls);
        Assert.Equal(0, endCalls);
        Assert.Equal(0, removeCalls);

        // Normal removal calls begin, remove, end
        HashSet<uint> passedIds = null;
        Assert.True(ArchiveAssetMutationCoordinator.TryRemoveAssetHosts(
            [0x10u, 0x20u, 0x10u],
            ids => { removeCalls++; passedIds = ids; },
            out var removedIds,
            () => beginCalls++,
            () => endCalls++));

        Assert.Equal(1, beginCalls);
        Assert.Equal(1, endCalls);
        Assert.Equal(1, removeCalls);
        Assert.Equal(2, removedIds.Count);
        Assert.Same(removedIds, passedIds);

        // Exception during remove still calls endTextureUpdates
        Assert.Throws<InvalidOperationException>((Action)(() =>
            ArchiveAssetMutationCoordinator.TryRemoveAssetHosts(
                [0x30u],
                _ => throw new InvalidOperationException("remove failed"),
                out _,
                () => beginCalls++,
                () => endCalls++)));
        Assert.Equal(2, beginCalls);
        Assert.Equal(2, endCalls);

        // Exception during beginTextureUpdates must NOT call endTextureUpdates
        Assert.Throws<InvalidOperationException>((Action)(() =>
            ArchiveAssetMutationCoordinator.TryRemoveAssetHosts(
                [0x40u],
                _ => removeCalls++,
                out _,
                () => throw new InvalidOperationException("begin failed"),
                () => endCalls++)));
        Assert.Equal(2, endCalls);
    }

    [Fact]
    public void ExecuteImportAsset_RespectsAutoLayersAndArchiveGuard()
    {
        var manualArchive = CreateArchive(autoLayers: false);
        try
        {
            bool dialogShown = false;
            AssetHost skipped = ArchiveAssetMutationCoordinator.ExecuteImportAsset(
                manualArchive,
                selectedLayerIndex: -1,
                canContinue: () => true,
                showInitialHeaderDialog: () => { dialogShown = true; return null; },
                showOverwriteDialog: _ => DialogResult.Cancel,
                showRetryHeaderDialog: r => r,
                confirmAssetType: _ => true,
                beginTransactionScope: () => new ActionDisposable(() => { }));

            Assert.Null(skipped);
            Assert.False(dialogShown);

            int layer = manualArchive.AddLayer(LayerType.Default);
            var record = new AssetRecord("IMPORTED_MRKR", new AssetKind(AssetType.Marker), AssetFlags.None, [1, 2, 3, 4], GameVersion.BFBB, Platform.GameCube);
            int txCount = 0;
            AssetHost imported = ArchiveAssetMutationCoordinator.ExecuteImportAsset(
                manualArchive,
                selectedLayerIndex: layer,
                canContinue: () => true,
                showInitialHeaderDialog: () => record,
                showOverwriteDialog: _ => DialogResult.Cancel,
                showRetryHeaderDialog: r => r,
                confirmAssetType: _ => true,
                beginTransactionScope: () => { txCount++; return new ActionDisposable(() => { }); });

            Assert.NotNull(imported);
            Assert.Equal(1, txCount);
            Assert.True(manualArchive.ContainsAsset(imported.AssetID));
        }
        finally
        {
            manualArchive.Dispose();
        }
    }

    [Fact]
    public void ExecuteHeaderEdit_AppliesRenameWithBatchedReferenceUpdatesAndRespectsGuard()
    {
        var archive = CreateArchive();
        try
        {
            AssetHost marker = AddMarkerHost(archive, "OLD_HDR_MRKR");
            uint oldId = marker.AssetID;
            const uint newId = 0x77001234u;

            bool confirmCalled = false;
            int txCount = 0;
            int propBatchCount = 0;

            HeaderEditResult? editResult = ArchiveAssetMutationCoordinator.ExecuteHeaderEdit(
                archive,
                marker,
                canContinue: () => true,
                showInitialHeaderDialog: initial => initial with { AssetID = newId, AssetName = "NEW_HDR_MRKR" },
                showOverwriteDialog: _ => DialogResult.Cancel,
                showRetryHeaderDialog: r => r,
                confirmAssetType: _ => { confirmCalled = true; return true; },
                beginTransactionScope: () => { txCount++; return new ActionDisposable(() => { }); },
                updateReferences: true,
                getReferenceArchives: () => [archive],
                beginPropertyChangeBatchForArchive: _ => { propBatchCount++; return new ActionDisposable(() => { }); });

            Assert.NotNull(editResult);
            Assert.Equal(oldId, editResult.Value.OldAssetID);
            Assert.Equal(newId, editResult.Value.UpdatedHost.AssetID);
            Assert.False(confirmCalled); // Same AssetKind skips confirmation
            Assert.Equal(1, txCount);
            Assert.Equal(1, propBatchCount);
            Assert.False(archive.ContainsAsset(oldId));
            Assert.True(archive.ContainsAsset(newId));

            // Archive swap during dialog aborts edit without mutating archive
            bool archiveStable = true;
            HeaderEditResult? aborted = ArchiveAssetMutationCoordinator.ExecuteHeaderEdit(
                archive,
                editResult.Value.UpdatedHost,
                canContinue: () => archiveStable,
                showInitialHeaderDialog: initial => { archiveStable = false; return initial with { AssetName = "SHOULD_ABORT" }; },
                showOverwriteDialog: _ => DialogResult.Cancel,
                showRetryHeaderDialog: r => r,
                confirmAssetType: _ => true,
                beginTransactionScope: () => { txCount++; return new ActionDisposable(() => { }); });

            Assert.Null(aborted);
            Assert.Equal(1, txCount);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void ExecuteTemplatePlacement_ReportsErrorAndPlacesOnSuccess()
    {
        var archive = CreateArchive(autoLayers: false);
        try
        {
            var coordinator = new AssetClipboardAndTemplateCoordinator(
                getClipboardText: () => string.Empty,
                setClipboardText: _ => { },
                readFileText: _ => string.Empty,
                getUserTemplatesFolder: () => string.Empty,
                getCurrentUserTemplate: () => string.Empty);
            string errorMsg = null;
            string errorTitle = null;

            // No layer selected with AutoLayers=false fails and invokes showPlacementError
            List<AssetHost> failed = ArchiveAssetMutationCoordinator.ExecuteTemplatePlacement(
                archive,
                coordinator,
                AssetTemplate.Marker,
                [new Vector3(1, 2, 3)],
                selectedLayerIndex: -1,
                confirmAssetTypes: _ => true,
                beginMutationBatch: () => new ActionDisposable(() => { }),
                beginTransactionScope: () => new ActionDisposable(() => { }),
                onHostsAdded: _ => { },
                showPlacementError: (msg, title) => { errorMsg = msg; errorTitle = title; });

            Assert.Null(failed);
            Assert.NotNull(errorMsg);

            int layer = archive.AddLayer(LayerType.Default);
            List<AssetHost> callbackAdded = null;
            List<AssetHost> placed = ArchiveAssetMutationCoordinator.ExecuteTemplatePlacement(
                archive,
                coordinator,
                AssetTemplate.Marker,
                [new Vector3(1, 2, 3)],
                selectedLayerIndex: layer,
                confirmAssetTypes: _ => true,
                beginMutationBatch: () => new ActionDisposable(() => { }),
                beginTransactionScope: () => new ActionDisposable(() => { }),
                onHostsAdded: hosts => callbackAdded = hosts,
                showPlacementError: (_, _) => { });

            Assert.NotNull(placed);
            Assert.Single(placed);
            Assert.Same(placed, callbackAdded);
            Assert.True(archive.ContainsAsset(placed[0].AssetID));
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void TryAddMultipleAssetHosts_AbortsCleanlyWhenCanContinueTurnsFalseDuringConfirmation()
    {
        var archive = CreateArchive();
        try
        {
            int layer = archive.AddLayer(LayerType.Default);
            AssetHost h1 = AssetHost.FromEvilHop(new MarkerAsset { Name = "GUARD_ABORT_MULTI_1" }, GameVersion.BFBB, Platform.GameCube);

            bool archiveStable = true;
            int batchCount = 0;
            int txCount = 0;
            int addedCallbackCount = 0;

            bool result = ArchiveAssetMutationCoordinator.TryAddMultipleAssetHosts(
                archive,
                [h1],
                layer,
                replaceExisting: false,
                confirmAssetTypes: _ =>
                {
                    archiveStable = false;
                    return true;
                },
                beginMutationBatch: () => { batchCount++; return new ActionDisposable(() => { }); },
                beginTransactionScope: () => { txCount++; return new ActionDisposable(() => { }); },
                onHostsAdded: _ => addedCallbackCount++,
                out List<AssetHost> addedHosts,
                canContinue: () => archiveStable);

            Assert.False(result);
            Assert.Null(addedHosts);
            Assert.Equal(0, batchCount);
            Assert.Equal(0, txCount);
            Assert.Equal(0, addedCallbackCount);
            Assert.Equal(0, archive.AssetCount);
            Assert.False(archive.ContainsAsset(h1.AssetID));
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void ExecuteTemplatePlacement_AbortsCleanlyWhenCanContinueTurnsFalseDuringConfirmation()
    {
        var archive = CreateArchive(autoLayers: false);
        try
        {
            int layer = archive.AddLayer(LayerType.Default);
            var coordinator = new AssetClipboardAndTemplateCoordinator(
                getClipboardText: () => string.Empty,
                setClipboardText: _ => { },
                readFileText: _ => string.Empty,
                getUserTemplatesFolder: () => string.Empty,
                getCurrentUserTemplate: () => string.Empty);

            bool archiveStable = true;
            int batchCount = 0;
            int txCount = 0;
            int addedCallbackCount = 0;
            int errorCount = 0;

            List<AssetHost> placed = ArchiveAssetMutationCoordinator.ExecuteTemplatePlacement(
                archive,
                coordinator,
                AssetTemplate.Marker,
                [new Vector3(1, 2, 3)],
                selectedLayerIndex: layer,
                confirmAssetTypes: _ =>
                {
                    archiveStable = false;
                    return true;
                },
                beginMutationBatch: () => { batchCount++; return new ActionDisposable(() => { }); },
                beginTransactionScope: () => { txCount++; return new ActionDisposable(() => { }); },
                onHostsAdded: _ => addedCallbackCount++,
                showPlacementError: (_, _) => errorCount++,
                canContinue: () => archiveStable);

            Assert.Null(placed);
            Assert.Equal(0, batchCount);
            Assert.Equal(0, txCount);
            Assert.Equal(0, addedCallbackCount);
            Assert.Equal(0, errorCount);
            Assert.Equal(0, archive.AssetCount);
        }
        finally
        {
            archive.Dispose();
        }
    }

    private sealed record FakeReferenceEditor(
        string Name,
        bool HasArchive,
        bool IsDisposed,
        bool IsDisposing,
        bool IsBusyOrClosing);

    [Fact]
    public void ExecuteHeaderEdit_AbortsWithoutMutatingWhenAssetRemovedDuringDialog()
    {
        var archive = CreateArchive();
        try
        {
            AssetHost marker = AddMarkerHost(archive, "REMOVE_DURING_EDIT");
            uint oldId = marker.AssetID;

            int txCount = 0;
            int getRefArchivesCount = 0;

            HeaderEditResult? result = ArchiveAssetMutationCoordinator.ExecuteHeaderEdit(
                archive,
                marker,
                canContinue: () => true,
                showInitialHeaderDialog: initial =>
                {
                    archive.RemoveAsset(oldId, false);
                    return initial with { AssetName = "SHOULD_NOT_APPLY" };
                },
                showOverwriteDialog: _ => DialogResult.Cancel,
                showRetryHeaderDialog: r => r,
                confirmAssetType: _ => true,
                beginTransactionScope: () => { txCount++; return new ActionDisposable(() => { }); },
                updateReferences: true,
                getReferenceArchives: () => { getRefArchivesCount++; return [archive]; });

            Assert.Null(result);
            Assert.Equal(0, txCount);
            Assert.Equal(0, getRefArchivesCount);
            Assert.Equal(0, archive.AssetCount);
            Assert.False(archive.ContainsAsset(oldId));
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void ExecuteHeaderEdit_UsesPostModalLayerIndexWhenAssetMovedDuringDialog()
    {
        var archive = CreateArchive(autoLayers: false);
        try
        {
            int layer0 = archive.AddLayer(LayerType.Default);
            int layer1 = archive.AddLayer(LayerType.Default);

            var initialRecord = new AssetRecord("MOVE_DURING_EDIT", new AssetKind(AssetType.Marker), AssetFlags.None, [1, 2, 3, 4], archive.Game, archive.Platform);
            AssetHost marker = archive.ImportAssetHosts([initialRecord], layer0, overwrite: true)[0];
            uint oldId = marker.AssetID;
            const uint newId = 0x77009999u;
            Assert.Equal(layer0, archive.GetLayerFromAssetID(oldId));

            HeaderEditResult? result = ArchiveAssetMutationCoordinator.ExecuteHeaderEdit(
                archive,
                marker,
                canContinue: () => true,
                showInitialHeaderDialog: record =>
                {
                    archive.RemoveAsset(oldId, false);
                    archive.ImportAssetHosts([record], layer1, overwrite: true);
                    Assert.Equal(layer1, archive.GetLayerFromAssetID(oldId));
                    return record with { AssetID = newId, AssetName = "MOVED_AND_EDITED" };
                },
                showOverwriteDialog: _ => DialogResult.Cancel,
                showRetryHeaderDialog: r => r,
                confirmAssetType: _ => true,
                beginTransactionScope: () => new ActionDisposable(() => { }));

            Assert.NotNull(result);
            Assert.Equal(oldId, result.Value.OldAssetID);
            Assert.Equal(newId, result.Value.UpdatedHost.AssetID);
            Assert.False(archive.ContainsAsset(oldId));
            Assert.True(archive.ContainsAsset(newId));
            Assert.Equal(layer1, archive.GetLayerFromAssetID(newId));
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void ExecuteImportAsset_AbortsWithoutMutatingWhenManualLayerRemovedDuringDialog()
    {
        var manualArchive = CreateArchive(autoLayers: false);
        try
        {
            _ = manualArchive.AddLayer(LayerType.Default);
            int layer1 = manualArchive.AddLayer(LayerType.Default);

            var record = new AssetRecord("STALE_LAYER_IMPORT", new AssetKind(AssetType.Marker), AssetFlags.None, [1, 2, 3, 4], GameVersion.BFBB, Platform.GameCube);
            int txCount = 0;

            AssetHost imported = ArchiveAssetMutationCoordinator.ExecuteImportAsset(
                manualArchive,
                selectedLayerIndex: layer1,
                canContinue: () => true,
                showInitialHeaderDialog: () =>
                {
                    manualArchive.RemoveLayer(layer1);
                    return record;
                },
                showOverwriteDialog: _ => DialogResult.Cancel,
                showRetryHeaderDialog: r => r,
                confirmAssetType: _ => true,
                beginTransactionScope: () => { txCount++; return new ActionDisposable(() => { }); });

            Assert.Null(imported);
            Assert.Equal(0, txCount);
            Assert.Equal(0, manualArchive.AssetCount);
            Assert.False(manualArchive.ContainsAsset(record.AssetID));
        }
        finally
        {
            manualArchive.Dispose();
        }
    }

    [Fact]
    public void FilterEligibleReferenceEditors_ExcludesNullNoArchiveDisposedDisposingAndBusyEditors()
    {
        Assert.Empty(ArchiveEditor.FilterEligibleReferenceEditors<FakeReferenceEditor>(
            null,
            e => e.HasArchive,
            e => e.IsDisposed,
            e => e.IsDisposing,
            e => e.IsBusyOrClosing));

        var eligible1 = new FakeReferenceEditor("eligible1", HasArchive: true, IsDisposed: false, IsDisposing: false, IsBusyOrClosing: false);
        var noArchive = new FakeReferenceEditor("noArchive", HasArchive: false, IsDisposed: false, IsDisposing: false, IsBusyOrClosing: false);
        var disposed = new FakeReferenceEditor("disposed", HasArchive: true, IsDisposed: true, IsDisposing: false, IsBusyOrClosing: false);
        var disposing = new FakeReferenceEditor("disposing", HasArchive: true, IsDisposed: false, IsDisposing: true, IsBusyOrClosing: false);
        var busy = new FakeReferenceEditor("busy", HasArchive: true, IsDisposed: false, IsDisposing: false, IsBusyOrClosing: true);
        var eligible2 = new FakeReferenceEditor("eligible2", HasArchive: true, IsDisposed: false, IsDisposing: false, IsBusyOrClosing: false);

        List<FakeReferenceEditor> filtered = ArchiveEditor.FilterEligibleReferenceEditors(
            [null, eligible1, noArchive, disposed, disposing, busy, eligible2],
            e => e.HasArchive,
            e => e.IsDisposed,
            e => e.IsDisposing,
            e => e.IsBusyOrClosing);

        Assert.Equal([eligible1, eligible2], filtered);
    }
}
