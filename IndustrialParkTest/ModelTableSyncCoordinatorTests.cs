using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using Asset = IndustrialPark.Assets.Asset;

namespace IndustrialParkTest;

public class ModelTableSyncCoordinatorTests
{
    private static Archive CreateHeadlessArchive(GameVersion game = GameVersion.BFBB, Platform platform = Platform.GameCube)
    {
        var archive = new Archive(
            platform,
            game,
            DateTime.UnixEpoch,
            "MODEL_TABLE_SYNC_TEST",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: HeadlessArchiveHost.Instance);
        archive.AddLayer(LayerType.Default);
        return archive;
    }

    private static AssetHost AddLegacyTableHost(Archive archive, Asset tableAsset)
    {
        tableAsset.SetGame(archive.Game);
        AssetHost host = AssetHost.FromLegacy(tableAsset, archive.Platform);
        archive.AddNewAssetHost(host, 0);
        return host;
    }

    [Fact]
    public void Constructor_ThrowsOnNullArguments_AndIdentifiesTrackedTableTypes()
    {
        var archive = CreateHeadlessArchive();

        Assert.Throws<ArgumentNullException>(() => new ModelTableSyncCoordinator(null, _ => { }));
        Assert.Throws<ArgumentNullException>(() => new ModelTableSyncCoordinator(archive, null));

        Assert.True(ModelTableSyncCoordinator.IsTrackedTableType(AssetType.PipeInfoTable));
        Assert.True(ModelTableSyncCoordinator.IsTrackedTableType(AssetType.LODTable));
        Assert.True(ModelTableSyncCoordinator.IsTrackedTableType(AssetType.CollisionTable));
        Assert.True(ModelTableSyncCoordinator.IsTrackedTableType(AssetType.SimpleShadowTable));

        Assert.False(ModelTableSyncCoordinator.IsTrackedTableType(AssetType.Model));
        Assert.False(ModelTableSyncCoordinator.IsTrackedTableType(AssetType.PickupTable));
        Assert.False(ModelTableSyncCoordinator.IsTrackedTableType(AssetType.JawDataTable));
        Assert.False(ModelTableSyncCoordinator.IsTrackedTableType(AssetType.SoundInfo));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Coordinator_TracksExistingAndAddedHosts_IgnoresNonTableHosts_AndForwardsPropertyChanges(bool useEvilHop)
    {
        var archive = CreateHeadlessArchive();
        AssetHost initialLodtHost = useEvilHop
            ? archive.TableManager.GetLODTHost(create: true)
            : AddLegacyTableHost(archive, new AssetLODT("initial_lodt"));

        var notifications = new List<AssetType>();
        using var coordinator = new ModelTableSyncCoordinator(archive, notifications.Add);

        Assert.Equal(1, coordinator.TrackedHostCount);
        Assert.Empty(notifications);

        // Existing table host property change fires notification via dual-path wiring.
        if (useEvilHop)
            initialLodtHost.NotifyAssetChanged(true);
        else
            initialLodtHost.LegacyAsset.InvokePropertyChanged(true);

        Assert.Equal([AssetType.LODTable], notifications);

        // Adding a non-tracked host does not track or notify.
        var jaw = new AssetJAW("ignored_jaw");
        jaw.SetGame(archive.Game);
        AssetHost jawHost = AssetHost.FromLegacy(jaw, archive.Platform);
        archive.AddNewAssetHost(jawHost, 0);
        jawHost.LegacyAsset.InvokePropertyChanged(true);
        Assert.Equal(1, coordinator.TrackedHostCount);
        Assert.Equal([AssetType.LODTable], notifications);

        // Adding PIPT, COLL, SHDW hosts tracks them and notifies on add and property change.
        AssetHost piptHost = useEvilHop
            ? archive.TableManager.GetPIPTHost(create: true)
            : AddLegacyTableHost(archive, new AssetPIPT("added_pipt"));
        AssetHost collHost = useEvilHop
            ? archive.TableManager.GetCOLLHost(create: true)
            : AddLegacyTableHost(archive, new AssetCOLL("added_coll"));
        AssetHost shdwHost = useEvilHop
            ? archive.TableManager.GetSHDWHost(create: true)
            : AddLegacyTableHost(archive, new AssetSHDW("added_shdw"));

        Assert.Equal(4, coordinator.TrackedHostCount);
        Assert.Equal(
            [AssetType.LODTable, AssetType.PipeInfoTable, AssetType.CollisionTable, AssetType.SimpleShadowTable],
            notifications);

        notifications.Clear();
        if (useEvilHop)
        {
            piptHost.NotifyAssetChanged(false);
            collHost.NotifyAssetChanged(true);
            shdwHost.NotifyAssetChanged(false);
        }
        else
        {
            piptHost.LegacyAsset.InvokePropertyChanged(false);
            collHost.LegacyAsset.InvokePropertyChanged(true);
            shdwHost.LegacyAsset.InvokePropertyChanged(false);
        }

        Assert.Equal([AssetType.PipeInfoTable, AssetType.CollisionTable, AssetType.SimpleShadowTable], notifications);

        // Removing a host untracks it, notifies, and prevents stale callbacks from old host.
        notifications.Clear();
        archive.RemoveAsset(collHost.AssetID);
        Assert.Equal(3, coordinator.TrackedHostCount);
        Assert.Equal([AssetType.CollisionTable], notifications);

        notifications.Clear();
        if (useEvilHop)
            collHost.NotifyAssetChanged(true);
        else
            collHost.LegacyAsset.InvokePropertyChanged(true);
        Assert.Empty(notifications);
    }

    [Fact]
    public void Coordinator_HostReplacementViaSetAssetData_RewiresAndDetachesOldHost()
    {
        var archive = CreateHeadlessArchive();
        AssetHost originalHost = archive.TableManager.GetLODTHost(create: true);
        byte[] snapshot = originalHost.ToAssetRecord().Data;

        var notifications = new List<AssetType>();
        using var coordinator = new ModelTableSyncCoordinator(archive, notifications.Add);

        archive.SetAssetData(originalHost.AssetID, snapshot, archive.Game, archive.Platform);

        AssetHost replacedHost = archive.TableManager.GetLODTHost(create: false);
        Assert.NotNull(replacedHost);
        Assert.NotSame(originalHost, replacedHost);
        Assert.Equal(1, coordinator.TrackedHostCount);
        Assert.Contains(AssetType.LODTable, notifications);

        // Old host must be unsubscribed.
        notifications.Clear();
        originalHost.NotifyAssetChanged(true);
        Assert.Empty(notifications);

        // New host must be subscribed.
        replacedHost.NotifyAssetChanged(true);
        Assert.Equal([AssetType.LODTable], notifications);
    }

    [Fact]
    public void Coordinator_LegacyHostReplacement_RewiresAndDetachesOldLegacyAsset()
    {
        var archive = CreateHeadlessArchive();
        var originalLegacy = new AssetLODT("legacy_lodt_replace");
        AssetHost originalHost = AddLegacyTableHost(archive, originalLegacy);

        var notifications = new List<AssetType>();
        using var coordinator = new ModelTableSyncCoordinator(archive, notifications.Add);

        var replacementLegacy = new AssetLODT("legacy_lodt_replace")
        {
            assetID = originalHost.AssetID
        };
        replacementLegacy.SetGame(archive.Game);
        AssetHost replacementHost = AssetHost.FromLegacy(replacementLegacy, archive.Platform);
        archive.AddNewAssetHost(replacementHost, 0);

        Assert.Equal(1, coordinator.TrackedHostCount);
        Assert.Contains(AssetType.LODTable, notifications);

        // Old legacy asset must be unsubscribed.
        notifications.Clear();
        originalLegacy.InvokePropertyChanged(true);
        Assert.Empty(notifications);

        // Replacement legacy asset must be subscribed.
        replacementLegacy.InvokePropertyChanged(true);
        Assert.Equal([AssetType.LODTable], notifications);
    }

    [Fact]
    public void Coordinator_SuppressNotifications_SupportsPerTypeGlobalNestedAndTracksHostsCreatedWhileSuppressed()
    {
        var archive = CreateHeadlessArchive();
        AssetHost lodtHost = archive.TableManager.GetLODTHost(create: true);

        var notifications = new List<AssetType>();
        using var coordinator = new ModelTableSyncCoordinator(archive, notifications.Add);

        // Per-type suppression blocks PIPT (including newly created host) while allowing LODT.
        AssetHost createdPiptHost;
        using (IDisposable piptScope = coordinator.SuppressNotifications(AssetType.PipeInfoTable))
        {
            createdPiptHost = archive.TableManager.GetPIPTHost(create: true);
            createdPiptHost.NotifyAssetChanged(true);
            lodtHost.NotifyAssetChanged(true);

            // Double-dispose of the scope should not underflow or break outer scopes.
            piptScope.Dispose();
        }

        Assert.Equal([AssetType.LODTable], notifications);
        Assert.Equal(2, coordinator.TrackedHostCount);

        // Host created inside suppression scope must still be tracked for future external edits.
        notifications.Clear();
        createdPiptHost.NotifyAssetChanged(true);
        Assert.Equal([AssetType.PipeInfoTable], notifications);

        // Nested global + per-type suppression.
        notifications.Clear();
        using (coordinator.SuppressNotifications())
        {
            using (coordinator.SuppressNotifications(AssetType.LODTable))
            {
                lodtHost.NotifyAssetChanged(true);
                createdPiptHost.NotifyAssetChanged(true);
            }

            // Still inside outer global suppression.
            lodtHost.NotifyAssetChanged(true);
            createdPiptHost.NotifyAssetChanged(true);
        }

        Assert.Empty(notifications);

        // Notifications resume after all scopes exit.
        lodtHost.NotifyAssetChanged(true);
        Assert.Equal([AssetType.LODTable], notifications);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Coordinator_Dispose_UnsubscribesAllArchiveAndHostHandlers_AndIsIdempotent(bool useEvilHop)
    {
        var archive = CreateHeadlessArchive();
        AssetHost piptHost = useEvilHop
            ? archive.TableManager.GetPIPTHost(create: true)
            : AddLegacyTableHost(archive, new AssetPIPT("pipt_dispose"));

        var notifications = new List<AssetType>();
        var coordinator = new ModelTableSyncCoordinator(archive, notifications.Add);

        coordinator.Dispose();
        coordinator.Dispose(); // Idempotent.
        Assert.Equal(0, coordinator.TrackedHostCount);

        // No leaked callbacks on property changes, additions, replacements, or removals.
        if (useEvilHop)
            piptHost.NotifyAssetChanged(true);
        else
            piptHost.LegacyAsset.InvokePropertyChanged(true);

        archive.TableManager.GetLODTHost(create: true);
        archive.RemoveAsset(piptHost.AssetID);

        Assert.Empty(notifications);
    }

    [Fact]
    public void Coordinator_ArchiveDispose_DoesNotEmitRemovalNotifications()
    {
        var archive = CreateHeadlessArchive();
        archive.TableManager.GetPIPTHost(create: true);
        archive.TableManager.GetLODTHost(create: true);

        var notifications = new List<AssetType>();
        using var coordinator = new ModelTableSyncCoordinator(archive, notifications.Add);

        archive.Dispose();

        Assert.Empty(notifications);
        Assert.Equal(0, coordinator.TrackedHostCount);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RoundTripUndoAndExternalEdit_PiptController_ReloadsClampsAndPreventsStaleOverwrite(bool useEvilHop)
    {
        const uint modelId = 0xAA110001u;
        var archive = CreateHeadlessArchive();
        if (!useEvilHop)
            AddLegacyTableHost(archive, new AssetPIPT("legacy_pipt"));

        var access = new TableManagerPiptAccess(() => archive.TableManager);
        var controller = new ModelPiptTableController(access);

        PiptEditorViewState lastState = null;
        int reloadCount = 0;
        using var coordinator = new ModelTableSyncCoordinator(archive, tableType =>
        {
            if (tableType == AssetType.PipeInfoTable)
            {
                reloadCount++;
                lastState = controller.Refresh(modelId);
            }
        });

        // Self-initiated create of entry 0 (suppressed -> no redundant reload).
        using (coordinator.SuppressNotifications(AssetType.PipeInfoTable))
        {
            lastState = controller.CreateEntry(modelId, archive.Game);
            lastState.CurrentEntry.SubObjectBits.FlagValueInt = 10u;
            lastState.CurrentEntry.PipeFlags = 0x00010001u;
            controller.NotifyEntryModified(modelId);
        }
        Assert.Equal(0, reloadCount);

        AssetHost piptHost = archive.TableManager.GetPIPTHost(create: false);
        Assert.Equal(useEvilHop, piptHost.IsEvilHopBacked);
        byte[] oneEntrySnapshot = piptHost.ToAssetRecord().Data;

        // Self-initiated create of entry 1 (viewing index 1 of 2).
        using (coordinator.SuppressNotifications(AssetType.PipeInfoTable))
        {
            lastState = controller.CreateEntry(modelId, archive.Game);
            lastState.CurrentEntry.SubObjectBits.FlagValueInt = 20u;
            lastState.CurrentEntry.PipeFlags = 0x00020002u;
            controller.NotifyEntryModified(modelId);
        }
        Assert.Equal(1, controller.CurrentIndex);
        Assert.Equal(2, controller.Entries.Count);

        // Undo creation of entry 1 via Archive.SetAssetData -> coordinator reloads and clamps index to 0.
        archive.SetAssetData(piptHost.AssetID, oneEntrySnapshot, archive.Game, archive.Platform);
        Assert.True(reloadCount > 0);
        Assert.NotNull(lastState);
        Assert.Equal(0, controller.CurrentIndex);
        Assert.Equal(1, lastState.TotalCount);
        Assert.Equal("1/1 entries", lastState.CountLabel);
        Assert.Equal(10u, lastState.CurrentEntry.SubObjectBits.FlagValueInt);
        Assert.Equal(0x00010001u, lastState.CurrentEntry.PipeFlags);

        // External edit modifies SubObjectBits on the active table host.
        int reloadsBeforeExternal = reloadCount;
        AssetHost currentHost = archive.TableManager.GetPIPTHost(create: false);
        if (currentHost.TryGetEvilHopAsset(out PipeInfoTableAsset evilPipt))
        {
            evilPipt.Entries[0].SubObjectBits = 77u;
            currentHost.NotifyAssetChanged(true);
        }
        else if (currentHost.TryGetLegacyAsset(out AssetPIPT legacyPipt))
        {
            legacyPipt.Entries[0].SubObjectBits.FlagValueInt = 77u;
            legacyPipt.InvokePropertyChanged(true);
        }

        Assert.Equal(reloadsBeforeExternal + 1, reloadCount);
        Assert.Equal(77u, lastState.CurrentEntry.SubObjectBits.FlagValueInt);

        // Subsequent edit in controller modifies PipeFlags -> must preserve external SubObjectBits = 77.
        using (coordinator.SuppressNotifications(AssetType.PipeInfoTable))
        {
            lastState.CurrentEntry.PipeFlags = 0x00030003u;
            controller.NotifyEntryModified(modelId);
        }

        IReadOnlyList<PipeInfo> persisted = access.GetEntriesForModel(modelId);
        Assert.Single(persisted);
        Assert.Equal(77u, persisted[0].SubObjectBits.FlagValueInt);
        Assert.Equal(0x00030003u, persisted[0].PipeFlags);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RoundTripUndoAndExternalEdit_LodtController_ReloadsAndPreventsStaleOverwrite(bool useEvilHop)
    {
        const uint modelId = 0xBB220002u;
        var archive = CreateHeadlessArchive();
        if (!useEvilHop)
            AddLegacyTableHost(archive, new AssetLODT("legacy_lodt"));

        var access = new TableManagerLodtAccess(() => archive.TableManager);
        var controller = new SingleEntryTableController<EntryLODT>(access);

        SingleEntryTableViewState<EntryLODT> lastState = null;
        int reloadCount = 0;
        using var coordinator = new ModelTableSyncCoordinator(archive, tableType =>
        {
            if (tableType == AssetType.LODTable)
            {
                reloadCount++;
                lastState = controller.Refresh(modelId);
            }
        });

        using (coordinator.SuppressNotifications(AssetType.LODTable))
        {
            lastState = controller.ToggleCreateOrRemove(modelId, () =>
            {
                var entry = new EntryLODT(archive.Game)
                {
                    BaseModel = modelId,
                    MaxDistance = 150f,
                    LOD1_MinDistance = 50f,
                    LOD2_MinDistance = 90f
                };
                entry.SetGame(archive.Game);
                return entry;
            });
        }
        Assert.Equal(0, reloadCount);

        AssetHost lodtHost = archive.TableManager.GetLODTHost(create: false);
        Assert.Equal(useEvilHop, lodtHost.IsEvilHopBacked);
        byte[] beforeEditSnapshot = lodtHost.ToAssetRecord().Data;

        // Edit MaxDistance to 500, then undo via Archive.SetAssetData.
        using (coordinator.SuppressNotifications(AssetType.LODTable))
        {
            lastState.Entry.MaxDistance = 500f;
            controller.NotifyEntryModified();
        }
        Assert.Equal(500f, (float)access.FindEntry(modelId).MaxDistance);

        archive.SetAssetData(lodtHost.AssetID, beforeEditSnapshot, archive.Game, archive.Platform);
        Assert.True(reloadCount > 0);
        Assert.Equal(150f, (float)lastState.Entry.MaxDistance);

        // Immediately edit LOD2_MinDistance -> must NOT overwrite MaxDistance back to stale 500!
        using (coordinator.SuppressNotifications(AssetType.LODTable))
        {
            lastState.Entry.LOD2_MinDistance = 110f;
            controller.NotifyEntryModified();
        }

        EntryLODT persisted = access.FindEntry(modelId);
        Assert.Equal(150f, (float)persisted.MaxDistance);
        Assert.Equal(110f, (float)persisted.LOD2_MinDistance);

        // External removal of table host resets state to Create.
        AssetHost currentHost = archive.TableManager.GetLODTHost(create: false);
        archive.RemoveAsset(currentHost.AssetID);
        Assert.False(lastState.HasEntry);
        Assert.Equal("Create", lastState.ActionButtonText);
        Assert.False(lastState.PropertyGridEnabled);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RoundTripUndoAndExternalEdit_CollController_ReloadsAndPreventsStaleOverwrite(bool useEvilHop)
    {
        const uint modelId = 0xCC330003u;
        var archive = CreateHeadlessArchive();
        if (!useEvilHop)
            AddLegacyTableHost(archive, new AssetCOLL("legacy_coll"));

        var access = new TableManagerCollAccess(() => archive.TableManager);
        var controller = new ModelCollTableController(access);

        SingleEntryTableViewState<EntryCOLL> lastState = null;
        using var coordinator = new ModelTableSyncCoordinator(archive, tableType =>
        {
            if (tableType == AssetType.CollisionTable)
                lastState = controller.Refresh(modelId);
        });

        using (coordinator.SuppressNotifications(AssetType.CollisionTable))
        {
            lastState = controller.ToggleCreateOrRemove(modelId, () =>
            {
                var entry = new EntryCOLL
                {
                    Model = modelId,
                    CollisionModel = 0x1001u,
                    CameraCollisionModel = 0x2002u
                };
                entry.SetGame(archive.Game);
                return entry;
            });
        }

        AssetHost collHost = archive.TableManager.GetCOLLHost(create: false);
        byte[] beforeEditSnapshot = collHost.ToAssetRecord().Data;

        // Local edit changes CollisionModel to 0x9999, then undo restores 0x1001.
        using (coordinator.SuppressNotifications(AssetType.CollisionTable))
        {
            lastState.Entry.CollisionModel = 0x9999u;
            controller.NotifyEntryModified();
        }
        Assert.Equal(0x9999u, (uint)access.FindEntry(modelId).CollisionModel);

        archive.SetAssetData(collHost.AssetID, beforeEditSnapshot, archive.Game, archive.Platform);
        Assert.Equal(0x1001u, (uint)lastState.Entry.CollisionModel);

        // Next edit changes CameraCollisionModel -> must preserve undone CollisionModel = 0x1001.
        using (coordinator.SuppressNotifications(AssetType.CollisionTable))
        {
            lastState.Entry.CameraCollisionModel = 0x3003u;
            controller.NotifyEntryModified();
        }

        EntryCOLL persisted = access.FindEntry(modelId);
        Assert.Equal(0x1001u, (uint)persisted.CollisionModel);
        Assert.Equal(0x3003u, (uint)persisted.CameraCollisionModel);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RoundTripUndoAndExternalEdit_ShdwController_ReloadsAndPreventsStaleOverwrite(bool useEvilHop)
    {
        const uint modelId = 0xDD440004u;
        var archive = CreateHeadlessArchive();
        if (!useEvilHop)
            AddLegacyTableHost(archive, new AssetSHDW("legacy_shdw"));

        var access = new TableManagerShdwAccess(() => archive.TableManager);
        var controller = new SingleEntryTableController<EntrySHDW>(access);

        SingleEntryTableViewState<EntrySHDW> lastState = null;
        using var coordinator = new ModelTableSyncCoordinator(archive, tableType =>
        {
            if (tableType == AssetType.SimpleShadowTable)
                lastState = controller.Refresh(modelId);
        });

        using (coordinator.SuppressNotifications(AssetType.SimpleShadowTable))
        {
            lastState = controller.ToggleCreateOrRemove(modelId, () =>
            {
                var entry = new EntrySHDW
                {
                    Model = modelId,
                    ShadowModel = 0x5001u,
                    Unknown = 7
                };
                entry.SetGame(archive.Game);
                return entry;
            });
        }

        AssetHost shdwHost = archive.TableManager.GetSHDWHost(create: false);
        byte[] beforeEditSnapshot = shdwHost.ToAssetRecord().Data;

        // External edit updates ShadowModel on live host directly.
        if (shdwHost.TryGetEvilHopAsset(out SimpleShadowTableAsset evilShdw))
        {
            SimpleShadowTableAsset.Entry updated = evilShdw.Entries[0];
            updated.ShadowModelId = new AssetId(0x6002u);
            evilShdw.Entries[0] = updated;
            shdwHost.NotifyAssetChanged(true);
        }
        else if (shdwHost.TryGetLegacyAsset(out AssetSHDW legacyShdw))
        {
            legacyShdw.Entries[0].ShadowModel = 0x6002u;
            legacyShdw.InvokePropertyChanged(true);
        }

        Assert.Equal(0x6002u, (uint)lastState.Entry.ShadowModel);

        // Next edit modifies Unknown -> must preserve external ShadowModel = 0x6002.
        using (coordinator.SuppressNotifications(AssetType.SimpleShadowTable))
        {
            lastState.Entry.Unknown = 42;
            controller.NotifyEntryModified();
        }

        EntrySHDW afterExternal = access.FindEntry(modelId);
        Assert.Equal(0x6002u, (uint)afterExternal.ShadowModel);
        Assert.Equal(42, afterExternal.Unknown);

        // Undo via Archive.SetAssetData restores original ShadowModel = 0x5001 and Unknown = 7.
        archive.SetAssetData(shdwHost.AssetID, beforeEditSnapshot, archive.Game, archive.Platform);
        Assert.Equal(0x5001u, (uint)lastState.Entry.ShadowModel);
        Assert.Equal(7, lastState.Entry.Unknown);

        // Subsequent edit on Unknown must preserve undone ShadowModel = 0x5001.
        using (coordinator.SuppressNotifications(AssetType.SimpleShadowTable))
        {
            lastState.Entry.Unknown = 99;
            controller.NotifyEntryModified();
        }

        EntrySHDW persisted = access.FindEntry(modelId);
        Assert.Equal(0x5001u, (uint)persisted.ShadowModel);
        Assert.Equal(99, persisted.Unknown);
    }
}
