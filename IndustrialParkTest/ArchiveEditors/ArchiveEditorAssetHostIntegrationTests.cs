using EvilHop.Assets;
using EvilHop.Serialization;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using IndustrialPark.Undo;
using SharpDX;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;
using IndustrialPark.Undo.Actions;
using IndustrialPark.ArchiveEditors.Other;
using LegacyAsset = IndustrialPark.Assets.Asset;

namespace IndustrialParkTest.ArchiveEditors;

[Collection("Asset reference display")]
public sealed class ArchiveEditorAssetHostIntegrationTests : IDisposable
{
    private readonly string tempRoot = Path.Combine(Path.GetTempPath(), $"ip_ae_host_mig_{Guid.NewGuid():N}");

    public ArchiveEditorAssetHostIntegrationTests()
    {
        Directory.CreateDirectory(tempRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(tempRoot))
            Directory.Delete(tempRoot, true);
    }

    private static AssetRecord CreateNativeRecord(AssetType assetType, GameVersion game, Platform platform, string nameOverride = null)
    {
        EvilHop.Assets.Asset fixture = EvilHopCodecParityFixtures.CreateAsset(assetType, game, platform);
        if (!string.IsNullOrEmpty(nameOverride))
        {
            fixture.Name = nameOverride;
            fixture.Id = new AssetId(new AssetID(nameOverride));
        }

        var profile = Serializer.Create(game, platform).Profile;
        byte[] bytes = AssetCodec.Write(fixture, profile);

        return new AssetRecord
        {
            AssetID = fixture.Id.Value,
            AssetKind = new AssetKind(assetType),
            Flags = AssetFlags.SourceVirtual,
            AssetName = fixture.Name,
            AssetFileName = "",
            Checksum = 0,
            Data = bytes,
            Game = game,
            Platform = platform,
            Alignment = 0,
            FileSize = bytes.Length
        };
    }

    private sealed class RecordingUndoHost : IUndoTransactionHost
    {
        public List<IReversibleAction> Actions { get; } = [];

        public object GetTransactionOwner(LegacyAsset asset) => null;
        public void BeginTransaction(object owner) { }
        public void EndTransaction(object owner) { }
        public void AddActionToTransaction(object owner, IReversibleAction action) => Actions.Add(action);
    }

    [Fact]
    public void AssetRepository_HostAddedAndHostRemoved_FireForNativeAndLegacyHostsAcrossLifecycle()
    {
        var repository = new AssetRepository(Platform.GameCube);
        var hostAdded = new List<AssetHost>();
        var hostRemoved = new List<(AssetHost Host, bool Disposing)>();
        var legacyAdded = new List<LegacyAsset>();
        var legacyRemoved = new List<(LegacyAsset Asset, bool Disposing)>();

        repository.HostAdded += hostAdded.Add;
        repository.HostRemoved += (host, disposing) => hostRemoved.Add((host, disposing));
        repository.AssetAdded += legacyAdded.Add;
        repository.AssetRemoved += (asset, disposing) => legacyRemoved.Add((asset, disposing));

        // 1. Add EvilHop-native host -> HostAdded fires, AssetAdded does not.
        var slideFixture = EvilHopCodecParityFixtures.CreateAsset(AssetType.SlideProperty, GameVersion.Incredibles, Platform.GameCube);
        var nativeHost = AssetHost.FromEvilHop(slideFixture, GameVersion.Incredibles, Platform.GameCube);
        repository.AddHost(nativeHost);

        Assert.Single(hostAdded, nativeHost);
        Assert.Empty(legacyAdded);
        Assert.Empty(hostRemoved);

        // 2. Re-committing exact same reference is a no-op with no event churn.
        repository.AddHost(nativeHost);
        Assert.Single(hostAdded);
        Assert.Empty(hostRemoved);

        // 3. Add legacy asset via Add(Asset) -> both AssetAdded and HostAdded fire.
        var counter = new DynaEnemyIN2Rat("EVENT_SIMP", Vector3.Zero);
        counter.SetGame(GameVersion.BFBB);
        repository.Add(counter);

        Assert.Equal(2, hostAdded.Count);
        Assert.Same(counter, hostAdded[1].LegacyAsset);
        Assert.Single(legacyAdded, counter);

        // 4. Replace native host with new host for same ID -> HostRemoved(old, false) then HostAdded(new).
        var slideReplacement = EvilHopCodecParityFixtures.CreateAsset(AssetType.SlideProperty, GameVersion.Incredibles, Platform.GameCube);
        slideReplacement.Id = slideFixture.Id;
        slideReplacement.Name = "REPLACED_SLIDE";
        var replacementHost = AssetHost.FromEvilHop(slideReplacement, GameVersion.Incredibles, Platform.GameCube);
        repository.AddHost(replacementHost);

        Assert.Single(hostRemoved);
        Assert.Same(nativeHost, hostRemoved[0].Host);
        Assert.False(hostRemoved[0].Disposing);
        Assert.Equal(3, hostAdded.Count);
        Assert.Same(replacementHost, hostAdded[2]);
        Assert.Empty(legacyRemoved);

        // 5. Remove native host -> HostRemoved(replacement, false), no AssetRemoved.
        repository.Remove(replacementHost.AssetID);
        Assert.Equal(2, hostRemoved.Count);
        Assert.Same(replacementHost, hostRemoved[1].Host);
        Assert.False(hostRemoved[1].Disposing);
        Assert.Empty(legacyRemoved);

        // 6. Dispose fires HostRemoved and AssetRemoved with isDisposingArchive == true for remaining hosts.
        repository.Dispose();
        Assert.Equal(3, hostRemoved.Count);
        Assert.Same(counter, hostRemoved[2].Host.LegacyAsset);
        Assert.True(hostRemoved[2].Disposing);
        Assert.Single(legacyRemoved);
        Assert.Same(counter, legacyRemoved[0].Asset);
        Assert.True(legacyRemoved[0].Disposing);
    }

    [Fact]
    public void ArchiveSubscriber_SetupUndoBuffer_AndAssetAddedAction_UndoRedoNativeHostsPreservingStorageAndBytes()
    {
        var archive = new Archive(
            Platform.GameCube,
            GameVersion.Incredibles,
            new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            "2025-01-01",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false);
        int layer = archive.AddLayer(LayerType.Default);

        var undoHost = new RecordingUndoHost();
        archive.Subscriber.SetupUndoBuffer(this, undoHost);

        var record = CreateNativeRecord(AssetType.SlideProperty, GameVersion.Incredibles, Platform.GameCube, "UNDO_SLIDE");
        AssetHost addedHost = archive.AddNewAssetHost(record, layer);
        Assert.True(addedHost.IsEvilHopBacked);
        Assert.Null(addedHost.LegacyAsset);

        // Verify SetupUndoBuffer recorded an AssetAddedAction for the native host.
        var addAction = Assert.Single(undoHost.Actions.OfType<AssetAddedAction>());
        Assert.Equal(record.AssetID, addAction.AssetID);
        Assert.False(addAction.AssetRemoved);
        Assert.Equal(record.Data, addAction.AssetData);

        // Undo addition -> removes native host from archive.
        addAction.Undo();
        Assert.False(archive.ContainsAsset(record.AssetID));

        // Redo addition -> restores native host as EvilHop-backed with exact byte parity.
        addAction.Redo();
        Assert.True(archive.TryGetHost(record.AssetID, out var restoredAfterRedo));
        Assert.True(restoredAfterRedo.IsEvilHopBacked);
        Assert.Null(restoredAfterRedo.LegacyAsset);
        Assert.Equal(record.Data, restoredAfterRedo.ToAssetRecord(GameVersion.Incredibles, Platform.GameCube).Data);

        // Now remove the native host and verify removal undo restores it as EvilHop-native.
        undoHost.Actions.Clear();
        archive.RemoveAsset(record.AssetID);
        Assert.False(archive.ContainsAsset(record.AssetID));

        var removeAction = Assert.Single(undoHost.Actions.OfType<AssetAddedAction>());
        Assert.Equal(record.AssetID, removeAction.AssetID);
        Assert.True(removeAction.AssetRemoved);

        removeAction.Undo();
        Assert.True(archive.TryGetHost(record.AssetID, out var restoredAfterRemoveUndo));
        Assert.True(restoredAfterRemoveUndo.IsEvilHopBacked);
        Assert.Null(restoredAfterRemoveUndo.LegacyAsset);
        Assert.Equal(record.Data, restoredAfterRemoveUndo.ToAssetRecord(GameVersion.Incredibles, Platform.GameCube).Data);

        removeAction.Redo();
        Assert.False(archive.ContainsAsset(record.AssetID));
    }

    [Fact]
    public void AssetListController_HostFilteringVisibilityMutationDiffAndSelectionTarget_HandleNativeAndLegacyHosts()
    {
        var slideFixture = EvilHopCodecParityFixtures.CreateAsset(AssetType.SlideProperty, GameVersion.Incredibles, Platform.GameCube);
        slideFixture.Name = "ICE_SLIDE_PROP";
        slideFixture.Id = new AssetId(new AssetID("ICE_SLIDE_PROP"));
        var nativeHost = AssetHost.FromEvilHop(slideFixture, GameVersion.Incredibles, Platform.GameCube);

        var legacyTrigger = new DynaEnemyIN2Rat("BOX_TRIGGER_01", Vector3.Zero);
        legacyTrigger.SetGame(GameVersion.Incredibles);
        var legacyHost = AssetHost.FromLegacy(legacyTrigger, Platform.GameCube);

        var allHosts = new[] { nativeHost, legacyHost };
        var byId = allHosts.ToDictionary(h => h.AssetID);
        var layers = new Dictionary<uint, int>
        {
            [nativeHost.AssetID] = 0,
            [legacyHost.AssetID] = 1
        };

        // 1. FilterHosts by name
        AssetHostSearchResult byName = AssetHostSearchAndDiffHelper.FilterHosts(
            "ice_slide",
            allHosts,
            byId.ContainsKey,
            id => byId[id],
            ArchiveEditor.GetAssetTypeDisplayName);
        Assert.False(byName.IsEmptyQuery);
        Assert.Single(byName.Hosts, nativeHost);

        // 2. FilterHosts by type display name
        AssetHostSearchResult byType = AssetHostSearchAndDiffHelper.FilterHosts(
            "SlideProperty",
            allHosts,
            byId.ContainsKey,
            id => byId[id],
            ArchiveEditor.GetAssetTypeDisplayName);
        Assert.Single(byType.Hosts, nativeHost);

        // 3. FilterHosts by hex ID without duplicates
        AssetHostSearchResult byHex = AssetHostSearchAndDiffHelper.FilterHosts(
            $"0x{nativeHost.AssetID:X8}",
            allHosts,
            byId.ContainsKey,
            id => byId[id],
            ArchiveEditor.GetAssetTypeDisplayName,
            s => Convert.ToUInt32(s, 16));
        Assert.False(byHex.HasInvalidAssetId);
        Assert.Single(byHex.Hosts, nativeHost);

        // 4. IsAssetVisible for AssetHost
        Assert.True(AssetListSelectionAndFilterPlanner.IsAssetVisible(nativeHost, AssetType.SlideProperty, autoLayers: false, selectedLayerIndex: 0, id => layers[id]));
        Assert.False(AssetListSelectionAndFilterPlanner.IsAssetVisible(nativeHost, AssetType.SlideProperty, autoLayers: false, selectedLayerIndex: 1, id => layers[id]));
        Assert.False(AssetListSelectionAndFilterPlanner.IsAssetVisible(nativeHost, AssetType.Trigger, autoLayers: true, selectedLayerIndex: -1, id => layers[id]));

        // 5. ComputeHostMutationDiff returns visible added native host and removed IDs
        AssetHostMutationDiff diff = AssetHostSearchAndDiffHelper.ComputeHostMutationDiff(
            addedAssetIds: [nativeHost.AssetID, nativeHost.AssetID, legacyHost.AssetID, 0xDEADBEEFu],
            removedAssetIds: [0x11111111u, 0x22222222u],
            currentlyListedIds: new HashSet<uint> { 0x11111111u },
            containsAsset: byId.ContainsKey,
            getHost: id => byId[id],
            selectedType: null,
            autoLayers: false,
            selectedLayerIndex: 0,
            getLayerFromAssetId: id => layers[id]);
        Assert.Equal([0x11111111u], diff.RemovedIds.ToArray());
        Assert.Single(diff.HostsToAdd, nativeHost);

        // 6. ResolveHostSelectionTarget handles layer switch and type selection for native host
        AssetSelectionTarget reload = AssetListSelectionAndFilterPlanner.ResolveHostSelectionTarget(
            [nativeHost],
            clearIfEmpty: true,
            dontChangeType: false,
            alwaysListAllAssets: false,
            currentSelectedType: null,
            autoLayers: false,
            currentLayerIndex: 1,
            containsAsset: byId.ContainsKey,
            getLayerFromAssetId: id => layers[id]);
        Assert.Equal(AssetSelectionAction.ReloadList, reload.Action);
        Assert.True(reload.LayerChanged);
        Assert.Equal(0, reload.TargetLayerIndex);
        Assert.Equal((AssetKind)AssetType.SlideProperty, reload.TargetType);
    }

    [Fact]
    public void AssetSelectionManager_MixedNativeAndLegacySelection_SynchronizesHostsLegacyProjectionAndFlags()
    {
        var manager = new AssetSelectionManager();
        int notifications = 0;
        manager.SelectionChanged += () => notifications++;

        var slideFixture = EvilHopCodecParityFixtures.CreateAsset(AssetType.SlideProperty, GameVersion.Incredibles, Platform.GameCube);
        var nativeHost = AssetHost.FromEvilHop(slideFixture, GameVersion.Incredibles, Platform.GameCube);

        var legacyCounter = new DynaEnemyIN2Rat("SEL_SIMP", Vector3.Zero);
        legacyCounter.SetGame(GameVersion.Incredibles);
        var legacyHost = AssetHost.FromLegacy(legacyCounter, Platform.GameCube);

        // Select mixed native + legacy hosts in one batch.
        manager.SetSelected([nativeHost, legacyHost]);

        Assert.Equal(1, notifications);
        Assert.Equal(2, manager.SelectedAssetCount);
        Assert.Equal(2, manager.SelectedHosts.Count);
        Assert.Contains(nativeHost, manager.SelectedHosts);
        Assert.Contains(legacyHost, manager.SelectedHosts);
        Assert.Equal([nativeHost.AssetID, legacyHost.AssetID], manager.SelectedAssetIDs.ToArray());
        Assert.True(nativeHost.IsSelected);
        Assert.True(legacyHost.IsSelected);
        Assert.True(legacyCounter.isSelected);

        // Legacy SelectedAssets projection contains only legacy-backed hosts.
        Assert.Single(manager.SelectedAssets, legacyCounter);

        // Selecting exact same set again is a no-op.
        manager.SetSelected([nativeHost, legacyHost]);
        Assert.Equal(1, notifications);

        // Unselecting native host removes it from SelectedHosts/SelectedAssetIDs while keeping legacy host selected.
        manager.Unselect(nativeHost);
        Assert.Equal(2, notifications);
        Assert.False(nativeHost.IsSelected);
        Assert.Single(manager.SelectedHosts, legacyHost);
        Assert.Single(manager.SelectedAssets, legacyCounter);

        // UnselectAll clears everything.
        manager.UnselectAll();
        Assert.Equal(3, notifications);
        Assert.Equal(0, manager.SelectedAssetCount);
        Assert.Empty(manager.SelectedHosts);
        Assert.Empty(manager.SelectedAssets);
        Assert.False(legacyHost.IsSelected);
        Assert.False(legacyCounter.isSelected);
    }

    [Fact]
    public void NameRepository_HostSubscriptions_TrackNativeHostsOnAddRemoveAndDispose()
    {
        var nameRepo = new NameRepository { Persistent = false };
        var archive = new Archive(
            Platform.GameCube,
            GameVersion.Incredibles,
            new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            "2025-01-01",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false);
        int layer = archive.AddLayer(LayerType.Default);

        nameRepo.RegisterSubscriptions(archive);

        var record = CreateNativeRecord(AssetType.SlideProperty, GameVersion.Incredibles, Platform.GameCube, "NAME_REPO_SLIDE");
        archive.AddNewAssetHost(record, layer);

        Assert.Equal("NAME_REPO_SLIDE", nameRepo.Get(record.AssetID));

        archive.RemoveAsset(record.AssetID);
        Assert.Equal($"0x{record.AssetID:X8}", nameRepo.Get(record.AssetID));

        // Re-add and verify Dispose respects Persistent flag.
        archive.AddNewAssetHost(record, layer);
        Assert.Equal("NAME_REPO_SLIDE", nameRepo.Get(record.AssetID));

        nameRepo.Persistent = true;
        archive.Dispose();
        Assert.Equal("NAME_REPO_SLIDE", nameRepo.Get(record.AssetID));

        nameRepo.Persistent = false;
        archive.Dispose();
        Assert.Equal($"0x{record.AssetID:X8}", nameRepo.Get(record.AssetID));
    }

    [Fact]
    public void ArchiveEditor_ApplyHeaderEditRecord_ReplacesNativeHostPreservingStorageAndLayer()
    {
        var archive = new Archive(
            Platform.GameCube,
            GameVersion.Incredibles,
            new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            "2025-01-01",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false);
        int layer = archive.AddLayer(LayerType.Default);

        var originalRecord = CreateNativeRecord(AssetType.SlideProperty, GameVersion.Incredibles, Platform.GameCube, "SLIDE_BEFORE");
        AssetHost originalHost = archive.AddNewAssetHost(originalRecord, layer);
        Assert.True(originalHost.IsEvilHopBacked);

        uint newId = new AssetID("SLIDE_AFTER");
        AssetRecord editedRecord = originalHost.ToAssetRecord(GameVersion.Incredibles, Platform.GameCube) with
        {
            AssetID = newId,
            AssetName = "SLIDE_AFTER"
        };

        AssetHost replacedHost = ArchiveEditor.ApplyHeaderEditRecord(
            archive,
            originalHost.AssetID,
            layer,
            editedRecord,
            updateReferences: false);

        Assert.NotNull(replacedHost);
        Assert.True(replacedHost.IsEvilHopBacked);
        Assert.Null(replacedHost.LegacyAsset);
        Assert.Equal(newId, replacedHost.AssetID);
        Assert.Equal("SLIDE_AFTER", replacedHost.AssetName);
        Assert.False(archive.ContainsAsset(originalRecord.AssetID));
        Assert.True(archive.ContainsAsset(newId));
        Assert.Equal(layer, archive.GetLayerFromAssetID(newId));
        byte[] replacedData = replacedHost.ToAssetRecord(GameVersion.Incredibles, Platform.GameCube).Data;
        Assert.Equal(originalRecord.Data.Length, replacedData.Length);
        Assert.Equal(newId, System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(replacedData));
        Assert.Equal(originalRecord.Data[4..], replacedData[4..]);
    }

    [Fact]
    public void AllEvilHopStoragePolicyOptInTypes_OpenBrowseSearchAndResolveIconsWithoutExceptions()
    {
        GameVersion[] allGames =
        [
            GameVersion.N100F,
            GameVersion.BFBB,
            GameVersion.Incredibles,
            GameVersion.TSSM,
            GameVersion.ROTU,
            GameVersion.Ratatouille
        ];

        Assert.Equal(82, EvilHopStoragePolicy.OptInAssetTypes.Count);
        Assert.Equal(124, EvilHopStoragePolicy.OptInDynamicKinds.Count);
        Assert.Contains(AssetType.Subtitles, EvilHopStoragePolicy.OptInAssetTypes);
        Assert.Contains(AssetType.PickupTable, EvilHopStoragePolicy.OptInAssetTypes);
        Assert.Contains(AssetType.PickupTypes, EvilHopStoragePolicy.OptInAssetTypes);

        foreach (AssetType assetType in EvilHopStoragePolicy.OptInAssetTypes)
        {
            GameVersion game = allGames.First(g => AssetSupport.Of(assetType, g) == SupportState.Typed);
            Platform platform = Platform.GameCube;
            string hipPath = Path.Combine(tempRoot, $"optin_{assetType}_{game}.hip");

            var record = CreateNativeRecord(assetType, game, platform, $"NATIVE_{assetType}");
            var package = ArchiveService.GeneratePackage(platform, game, new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc), "2025-01-01");
            var layers = new List<ArchiveLayerEntry>
            {
                new() { Type = LayerType.Default, AssetIds = [record.AssetID], DebugValue = -1 }
            };
            var container = new ArchiveContainer(game, platform, package, [record], layers, new ArchiveHipbMetadata());
            new EvilHopContainerAdapter().Save(container, hipPath, includeHipb: true);

            var openResult = Archive.Open(hipPath, new ArchiveOpenOptions
            {
                Subscriptions = false,
                Host = HeadlessArchiveHost.Instance,
                KnownGame = game,
                KnownPlatform = platform
            });

            Assert.Empty(openResult.Errors);
            Archive archive = openResult.Archive;

            // Layer enumeration + GetHost succeeds without KeyNotFoundException.
            var layerHosts = archive.GetLayerAssetIDs(0).Select(archive.GetHost).ToList();
            AssetHost host = Assert.Single(layerHosts);
            Assert.True(host.IsEvilHopBacked);
            Assert.Null(host.LegacyAsset);

            // Search by name, type, and hex ID returns the native host cleanly.
            var searchResult = AssetHostSearchAndDiffHelper.FilterHosts(
                host.AssetName,
                archive.Hosts,
                archive.ContainsAsset,
                archive.GetHost,
                ArchiveEditor.GetAssetTypeDisplayName);
            Assert.Single(searchResult.Hosts, host);

            // Icon key resolution works cleanly for the host's AssetKind.
            string iconKey = AssetIconPackLoader.ResolveImageKey(
                host.AssetKind,
                subtype: null,
                customImageKeys: null,
                subtypeImageKeys: null,
                hasImageKey: key => key == "Default");
            Assert.Equal("Default", iconKey);
        }
    }

    [Fact]
    public void AssetHost_MetadataProperties_ReflectDirectMutationsOnLegacyAndEvilHopAssets()
    {
        var archive = new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.Now, "direct_mutation_test", false, false, false);
        int layer = archive.AddLayer();
        var legacy = new DynaEnemyIN2Rat("trig_old_name", Vector3.Zero);
        archive.AddNewAssetHost(AssetHost.FromLegacy(legacy, archive.Platform), layer);

        AssetHost legacyHost = archive.GetHost(legacy.assetID);
        Assert.Equal("trig_old_name", legacyHost.AssetName);
        Assert.False(legacyHost.IsInvisible);
        Assert.False(legacyHost.IsSelected);

        // Mutate the underlying legacy asset directly (as SelectionAndDisplayNameBatchingTests and legacy UI code do).
        legacy.assetName = "trig_new_name";
        legacy.assetFileName = "trig_new.dat";
        legacy.isInvisible = true;
        legacy.isSelected = true;
        legacy.flags = AssetFlags.SourceVirtual;
        legacy.checksum = 0x12345678;

        Assert.Equal("trig_new_name", legacyHost.AssetName);
        Assert.Equal("trig_new.dat", legacyHost.AssetFileName);
        Assert.True(legacyHost.IsInvisible);
        Assert.True(legacyHost.IsSelected);
        Assert.Equal(AssetFlags.SourceVirtual, legacyHost.Flags);
        Assert.Equal(0x12345678, legacyHost.Checksum);

        // Round-tripping via ToAssetRecord must preserve the direct legacy mutation rather than clobbering it.
        AssetRecord legacyRecord = legacyHost.ToAssetRecord(GameVersion.BFBB, Platform.GameCube);
        Assert.Equal("trig_new_name", legacyRecord.AssetName);
        Assert.Equal("trig_new.dat", legacyRecord.AssetFileName);

        // Also verify direct mutations on an EvilHop-backed asset are reflected immediately.
        var evilTimer = new TimerAsset
        {
            Id = new AssetId(BKDRHash.Calculate("EVIL_OLD_NAME")),
            Name = "EVIL_OLD_NAME",
            FileName = "old.dat",
            Seconds = 5f
        };
        var evilHost = AssetHost.FromEvilHop(evilTimer, GameVersion.BFBB, Platform.GameCube);
        evilTimer.Name = "EVIL_NEW_NAME";
        evilTimer.FileName = "new.dat";
        evilTimer.Physical.Flags = AssetFlags.SourceFile;
        evilTimer.Physical.Checksum = 0x55667788u;

        Assert.Equal("EVIL_NEW_NAME", evilHost.AssetName);
        Assert.Equal("new.dat", evilHost.AssetFileName);
        Assert.Equal(AssetFlags.SourceFile, evilHost.Flags);
        Assert.Equal(0x55667788, evilHost.Checksum);

        AssetRecord evilRecord = evilHost.ToAssetRecord(GameVersion.BFBB, Platform.GameCube);
        Assert.Equal("EVIL_NEW_NAME", evilRecord.AssetName);
        Assert.Equal("new.dat", evilRecord.AssetFileName);
    }
}
