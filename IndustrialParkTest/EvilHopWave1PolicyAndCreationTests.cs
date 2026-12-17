using EvilHop.Assets;
using EvilHop.Serialization;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;
using EvilAsset = EvilHop.Assets.Asset;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public sealed class EvilHopWave1PolicyAndCreationTests : IDisposable
{
    private readonly string tempRoot = Path.Combine(Path.GetTempPath(), $"ip_wave1_policy_{Guid.NewGuid():N}");

    private static readonly GameVersion[] AllGames =
    [
        GameVersion.N100F,
        GameVersion.BFBB,
        GameVersion.Incredibles,
        GameVersion.TSSM,
        GameVersion.ROTU,
        GameVersion.Ratatouille
    ];

    private static readonly AssetType[] Wave1AssetTypes =
    [
        AssetType.Counter,
        AssetType.Conditional,
        AssetType.Timer,
        AssetType.Dispatcher,
        AssetType.Portal,
        AssetType.Surface,
        AssetType.SurfaceMapper,
        AssetType.CutsceneManager,
        AssetType.DiscoFloor,
        AssetType.Gust,
        AssetType.LobMaster,
        AssetType.Projectile,
        AssetType.ParticleEmitter,
        AssetType.ParticleEmitterProperty,
        AssetType.ParticleSystem,
        AssetType.Shrapnel,
        AssetType.AnimationTable,
        AssetType.DestructibleAsset,
        AssetType.SplinePath,
        AssetType.UIMotion,
        AssetType.PickupTypes,
        AssetType.Environment,
        AssetType.LightKit,
        AssetType.PickupTable
    ];

    private static readonly DynamicKind[] Wave1DynamicKinds =
    [
        DynamicKind.BusStop,
        DynamicKind.Flythrough,
        DynamicKind.RaceTimer,
        DynamicKind.TalkBox,
        DynamicKind.TaskBox
    ];

    public EvilHopWave1PolicyAndCreationTests()
    {
        Directory.CreateDirectory(tempRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(tempRoot))
            Directory.Delete(tempRoot, true);
    }

    private static GameVersion FindSupportedGame(AssetType assetType) =>
        AllGames.First(g => AssetSupport.Of(assetType, g) == SupportState.Typed);

    private static (GameVersion Game, short Version) FindSupportedDynamic(DynamicKind dynamicKind)
    {
        foreach (GameVersion game in AllGames)
        {
            for (short version = 0; version <= 32; version++)
            {
                if (AssetSupport.Of(dynamicKind, game, version) == SupportState.Typed)
                    return (game, version);
            }
        }

        throw new InvalidOperationException($"No Typed support found for DynamicKind.{dynamicKind}.");
    }

    private static void SaveSingleRecordArchive(string path, AssetRecord record, GameVersion game, Platform platform)
    {
        var package = ArchiveService.GeneratePackage(platform, game, new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc), "2025-01-01");
        var layers = new List<ArchiveLayerEntry>
        {
            new() { Type = LayerType.Default, AssetIds = [record.AssetID], DebugValue = -1 }
        };
        var container = new ArchiveContainer(game, platform, package, [record], layers, new ArchiveHipbMetadata());
        new EvilHopContainerAdapter().Save(container, path, includeHipb: true);
    }

    [Fact]
    public void Policy_DynamicKinds_EvaluatesTypedSupportAndExcludesJspInfoAndNonLogicDynamics()
    {
        Assert.Equal(42, EvilHopStoragePolicy.OptInAssetTypes.Count);
        Assert.Equal(5, EvilHopStoragePolicy.OptInDynamicKinds.Count);

        foreach (var assetType in Wave1AssetTypes)
        {
            Assert.True(EvilHopStoragePolicy.IsOptInAssetType(assetType));
            Assert.True(EvilHopStoragePolicy.IsOptInKind(new AssetKind(assetType)));
        }

        foreach (var dynamicKind in Wave1DynamicKinds)
        {
            Assert.True(EvilHopStoragePolicy.IsOptInDynamicKind(dynamicKind));
            Assert.True(EvilHopStoragePolicy.IsOptInKind(AssetKind.FromDynamic(dynamicKind)));

            var (game, version) = FindSupportedDynamic(dynamicKind);
            var fixture = EvilHopCodecParityFixtures.CreateDynamicAsset(dynamicKind, game, version, Platform.GameCube);
            var bytes = AssetCodec.Write(fixture, Serializer.Create(game, Platform.GameCube).Profile);
            var record = new AssetRecord
            {
                AssetID = fixture.Id.Value,
                AssetKind = AssetKind.FromDynamic(dynamicKind),
                Flags = AssetFlags.SourceVirtual,
                AssetName = fixture.Name,
                AssetFileName = "",
                Data = bytes,
                Game = game,
                Platform = Platform.GameCube,
                FileSize = bytes.Length
            };

            Assert.True(EvilHopStoragePolicy.ShouldStoreAsEvilHop(record, game, Platform.GameCube));

            // Unsupported game/version must return false because AssetHost.GetEvilHopSupport != Typed.
            var unsupportedGame = AllGames.First(g => AssetSupport.Of(dynamicKind, g, version) != SupportState.Typed);
            Assert.False(EvilHopStoragePolicy.ShouldStoreAsEvilHop(record with { Game = unsupportedGame }, unsupportedGame, Platform.GameCube));
        }

        // Non-opted-in dynamics remain excluded even when EvilHop has Typed support.
        var pointerFixture = EvilHopCodecParityFixtures.CreateDynamicAsset(DynamicKind.Pointer, GameVersion.BFBB, 1, Platform.GameCube);
        var pointerBytes = AssetCodec.Write(pointerFixture, Serializer.Create(GameVersion.BFBB, Platform.GameCube).Profile);
        var pointerRecord = new AssetRecord("EXCLUDED_POINTER", AssetKind.FromDynamic(DynamicKind.Pointer), AssetFlags.SourceVirtual, pointerBytes, GameVersion.BFBB, Platform.GameCube);
        Assert.False(EvilHopStoragePolicy.ShouldStoreAsEvilHop(pointerRecord, GameVersion.BFBB, Platform.GameCube));

        // JSPInfo remains excluded.
        var jspInfoRecord = new AssetRecord("EXCLUDED_JSPINFO", AssetKind.JspInfo, AssetFlags.SourceVirtual, [1, 2, 3, 4], GameVersion.BFBB, Platform.GameCube);
        Assert.False(EvilHopStoragePolicy.ShouldStoreAsEvilHop(jspInfoRecord, GameVersion.BFBB, Platform.GameCube));
    }

    [Fact]
    public void Wave1AssetTypes_OpenEditImportAndSave_PreserveEvilHopStorageAndExactByteParity()
    {
        foreach (AssetType assetType in Wave1AssetTypes)
        {
            GameVersion game = FindSupportedGame(assetType);
            Platform platform = Platform.GameCube;

            EvilAsset fixture = EvilHopCodecParityFixtures.CreateAsset(assetType, game, platform);
            byte[] expectedBytes = AssetCodec.Write(fixture, Serializer.Create(game, platform).Profile);

            var record = new AssetRecord
            {
                AssetID = fixture.Id.Value,
                AssetKind = new AssetKind(assetType),
                Flags = AssetFlags.SourceVirtual,
                AssetName = fixture.Name,
                AssetFileName = fixture.FileName ?? "",
                Checksum = 0,
                Data = expectedBytes,
                Game = game,
                Platform = platform,
                Alignment = 0,
                FileSize = expectedBytes.Length
            };

            string sourcePath = Path.Combine(tempRoot, $"w1_src_{assetType}_{game}.hip");
            string savedPath = Path.Combine(tempRoot, $"w1_out_{assetType}_{game}.hip");
            SaveSingleRecordArchive(sourcePath, record, game, platform);

            // 1. Open archive -> hosted natively as EvilHop-backed with zero errors.
            var openResult = Archive.Open(sourcePath, new ArchiveOpenOptions
            {
                Subscriptions = false,
                Host = HeadlessArchiveHost.Instance,
                KnownGame = game,
                KnownPlatform = platform
            });

            Assert.Empty(openResult.Errors);
            Archive archive = openResult.Archive;
            Assert.True(archive.TryGetHost(record.AssetID, out AssetHost host));
            Assert.True(host.IsEvilHopBacked, $"Expected {assetType} ({game}) to open as EvilHop-backed.");
            Assert.Null(host.LegacyAsset);
            Assert.Equal(SupportState.Typed, host.SupportState);

            // 2. Save archive -> exact byte parity on disk.
            archive.Save(savedPath);
            var savedContainer = new EvilHopContainerAdapter().Load(savedPath, knownGame: game);
            var savedRecord = Assert.Single(savedContainer.Assets, a => a.AssetID == record.AssetID);
            Assert.Equal(expectedBytes, savedRecord.Data);

            // 3. Edit host metadata and verify mutation persists on save without LegacyAsset.
            host.AssetFileName = $"edited_{assetType}.dat";
            host.NotifyAssetChanged();
            string editedPath = Path.Combine(tempRoot, $"w1_edit_{assetType}_{game}.hip");
            archive.Save(editedPath);
            var editedContainer = new EvilHopContainerAdapter().Load(editedPath, knownGame: game);
            var editedRecord = Assert.Single(editedContainer.Assets, a => a.AssetID == record.AssetID);
            Assert.Equal($"edited_{assetType}.dat", editedRecord.AssetFileName);
            Assert.Equal(expectedBytes, editedRecord.Data);

            // 4. Import into a fresh archive via ImportAssetHosts -> stays EvilHop-backed with byte parity.
            var importArchive = new Archive(platform, game, new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc), "2025-01-01", autoLayers: false, addDefaultAssets: false, subscriptions: false);
            int layer = importArchive.AddLayer(LayerType.Default);
            var imported = importArchive.ImportAssetHosts([record], layer, overwrite: true);
            AssetHost importedHost = Assert.Single(imported);
            Assert.True(importedHost.IsEvilHopBacked);
            Assert.Null(importedHost.LegacyAsset);
            Assert.Equal(expectedBytes, importedHost.ToAssetRecord(game, platform).Data);
        }
    }

    [Fact]
    public void Wave1LogicDynamicKinds_OpenEditImportAndSave_PreserveEvilHopStorageAndExactByteParity()
    {
        foreach (DynamicKind dynamicKind in Wave1DynamicKinds)
        {
            var (game, version) = FindSupportedDynamic(dynamicKind);
            Platform platform = Platform.GameCube;

            DynamicAsset fixture = EvilHopCodecParityFixtures.CreateDynamicAsset(dynamicKind, game, version, platform);
            byte[] expectedBytes = AssetCodec.Write(fixture, Serializer.Create(game, platform).Profile);

            var record = new AssetRecord
            {
                AssetID = fixture.Id.Value,
                AssetKind = AssetKind.FromDynamic(dynamicKind),
                Flags = AssetFlags.SourceVirtual,
                AssetName = fixture.Name,
                AssetFileName = fixture.FileName ?? "",
                Checksum = 0,
                Data = expectedBytes,
                Game = game,
                Platform = platform,
                Alignment = 0,
                FileSize = expectedBytes.Length
            };

            string sourcePath = Path.Combine(tempRoot, $"w1_dyna_src_{dynamicKind}_{game}.hip");
            string savedPath = Path.Combine(tempRoot, $"w1_dyna_out_{dynamicKind}_{game}.hip");
            SaveSingleRecordArchive(sourcePath, record, game, platform);

            // 1. Open archive -> hosted natively as EvilHop-backed with zero errors.
            var openResult = Archive.Open(sourcePath, new ArchiveOpenOptions
            {
                Subscriptions = false,
                Host = HeadlessArchiveHost.Instance,
                KnownGame = game,
                KnownPlatform = platform
            });

            Assert.Empty(openResult.Errors);
            Archive archive = openResult.Archive;
            Assert.True(archive.TryGetHost(record.AssetID, out AssetHost host));
            Assert.True(host.IsEvilHopBacked, $"Expected DynamicKind.{dynamicKind} ({game} v{version}) to open as EvilHop-backed.");
            Assert.Null(host.LegacyAsset);
            Assert.Equal(SupportState.Typed, host.SupportState);
            Assert.Equal(AssetKind.FromDynamic(dynamicKind), host.AssetKind);

            // 2. Save archive -> exact byte parity on disk.
            archive.Save(savedPath);
            var savedContainer = new EvilHopContainerAdapter().Load(savedPath, knownGame: game);
            var savedRecord = Assert.Single(savedContainer.Assets, a => a.AssetID == record.AssetID);
            Assert.Equal(expectedBytes, savedRecord.Data);

            // 3. Edit host metadata and verify round-trip.
            host.AssetFileName = $"edited_{dynamicKind}.dat";
            host.NotifyAssetChanged();
            string editedPath = Path.Combine(tempRoot, $"w1_dyna_edit_{dynamicKind}_{game}.hip");
            archive.Save(editedPath);
            var editedContainer = new EvilHopContainerAdapter().Load(editedPath, knownGame: game);
            var editedRecord = Assert.Single(editedContainer.Assets, a => a.AssetID == record.AssetID);
            Assert.Equal($"edited_{dynamicKind}.dat", editedRecord.AssetFileName);
            Assert.Equal(expectedBytes, editedRecord.Data);

            // 4. Import into a fresh archive via ImportAssetHosts -> stays EvilHop-backed with byte parity.
            var importArchive = new Archive(platform, game, new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc), "2025-01-01", autoLayers: false, addDefaultAssets: false, subscriptions: false);
            int layer = importArchive.AddLayer(LayerType.Default);
            var imported = importArchive.ImportAssetHosts([record], layer, overwrite: true);
            AssetHost importedHost = Assert.Single(imported);
            Assert.True(importedHost.IsEvilHopBacked);
            Assert.Null(importedHost.LegacyAsset);
            Assert.Equal(expectedBytes, importedHost.ToAssetRecord(game, platform).Data);
        }
    }

    [Fact]
    public void TemplatePlacement_RoutesOptInTypesAndLogicDynamicsToEvilHop_AndKeepsSelectionWorking()
    {
        var archive = new Archive(
            Platform.GameCube,
            GameVersion.BFBB,
            new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            "2025-01-01",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false);
        int layer = archive.AddLayer(LayerType.Default);

        var coordinator = new AssetClipboardAndTemplateCoordinator(
            getClipboardText: () => "",
            setClipboardText: _ => { });
        var selection = new AssetSelectionManager();

        AssetTemplate[] optInTemplates =
        [
            AssetTemplate.Counter,
            AssetTemplate.Conditional,
            AssetTemplate.Timer,
            AssetTemplate.Dispatcher,
            AssetTemplate.Portal,
            AssetTemplate.Surface,
            AssetTemplate.Surface_Mapper,
            AssetTemplate.Disco_Floor,
            AssetTemplate.Gust,
            AssetTemplate.Shrapnel,
            AssetTemplate.Destructible,
            AssetTemplate.Environment,
            AssetTemplate.Bus_Stop,
            AssetTemplate.Flythrough,
            AssetTemplate.Flythrough_Widget,
            AssetTemplate.Checkpoint_Talkbox
        ];

        foreach (AssetTemplate template in optInTemplates)
        {
            TemplateHostPlacementResult placement = coordinator.PrepareTemplatePlacementHosts(
                template,
                new Vector3(1f, 2f, 3f),
                autoLayers: false,
                selectedLayerIndex: layer,
                GameVersion.BFBB,
                Platform.GameCube,
                archive.ContainsAsset);

            Assert.True(placement.Succeeded, $"Template {template} failed: {placement.ErrorMessage}");
            Assert.NotNull(placement.Hosts);
            Assert.NotEmpty(placement.Hosts);

            List<AssetHost> added = archive.AddMultipleAssetHosts(placement.Hosts, layer, overwrite: false);
            Assert.Equal(placement.Hosts.Count, added.Count);

            // Selection manager keeps newly placed EvilHop-backed hosts selected without requiring LegacyAsset.
            selection.SetSelected(added);
            Assert.Equal(added.Count, selection.SelectedAssetCount);

            foreach (AssetHost host in added)
            {
                Assert.True(host.IsSelected);
                Assert.Contains(host, selection.SelectedHosts);

                AssetRecord record = host.ToAssetRecord(GameVersion.BFBB, Platform.GameCube);
                if (EvilHopStoragePolicy.ShouldStoreAsEvilHop(record, GameVersion.BFBB, Platform.GameCube))
                {
                    Assert.True(host.IsEvilHopBacked, $"Template {template} asset {host.AssetKind} should be EvilHop-backed.");
                    Assert.Null(host.LegacyAsset);
                }
                else
                {
                    Assert.False(host.IsEvilHopBacked, $"Template {template} non-opted-in companion {host.AssetKind} should remain legacy-backed.");
                    Assert.NotNull(host.LegacyAsset);
                }
            }
        }

        // Non-opted-in template falls back cleanly to legacy storage.
        TemplateHostPlacementResult nonOptInPlacement = coordinator.PrepareTemplatePlacementHosts(
            AssetTemplate.Box_Trigger,
            Vector3.Zero,
            autoLayers: false,
            selectedLayerIndex: layer,
            GameVersion.BFBB,
            Platform.GameCube,
            archive.ContainsAsset);
        Assert.True(nonOptInPlacement.Succeeded);
        AssetHost triggerHost = Assert.Single(archive.AddMultipleAssetHosts(nonOptInPlacement.Hosts, layer, overwrite: false));
        Assert.False(triggerHost.IsEvilHopBacked);
        Assert.NotNull(triggerHost.LegacyAsset);

        // Passing legacy-wrapped opted-in assets directly to Archive.AddMultipleAssetHosts also upgrades them to EvilHop.
        var legacyCounter = new AssetCNTR("UPGRADED_LEGACY_CNTR") { Count = 12 };
        legacyCounter.SetGame(GameVersion.BFBB);
        var upgradedHosts = archive.AddMultipleAssetHosts([AssetHost.FromLegacy(legacyCounter, Platform.GameCube)], layer, overwrite: false);
        AssetHost upgraded = Assert.Single(upgradedHosts);
        Assert.True(upgraded.IsEvilHopBacked);
        Assert.Null(upgraded.LegacyAsset);
        Assert.Equal(12, Assert.IsType<CounterAsset>(upgraded.EvilHopAsset).InitialValue);

        // Save and reload the entire template archive to verify clean round-trip.
        string savedPath = Path.Combine(tempRoot, "wave1_templates.hip");
        archive.Save(savedPath);
        var reopened = Archive.Open(savedPath, new ArchiveOpenOptions
        {
            Subscriptions = false,
            Host = HeadlessArchiveHost.Instance,
            KnownGame = GameVersion.BFBB,
            KnownPlatform = Platform.GameCube
        });
        // AssetTemplate.Flythrough also creates a non-opted-in legacy AssetFLY companion initialized with
        // 0 frames (0 serialized bytes), which legitimately emits ErrorReason.NoData on reopen.
        // Every EvilHop-backed asset and all other assets must round-trip with zero errors.
        AssetError expectedLegacyFlyError = Assert.Single(reopened.Errors);
        Assert.Equal(ErrorReason.NoData, expectedLegacyFlyError.reason);
        Assert.Equal(new AssetKind(AssetType.Fly), expectedLegacyFlyError.assetType);
        Assert.False(reopened.Archive.GetHost(expectedLegacyFlyError.assetID).IsEvilHopBacked);
        Assert.Equal(archive.AssetCount, reopened.Archive.AssetCount);
    }

    [Fact]
    public void EmptyPayloadCreation_ProducesValidEvilHopHostsForAllOptInTypesAndDynamics_AndFallsBackForExcluded()
    {
        // 1. All 42 opted-in AssetTypes produce valid default EvilHop-backed hosts when Data is empty.
        foreach (AssetType assetType in EvilHopStoragePolicy.OptInAssetTypes)
        {
            GameVersion game = FindSupportedGame(assetType);
            Platform platform = Platform.GameCube;

            var emptyRecord = new AssetRecord
            {
                AssetID = new AssetID($"EMPTY_{assetType}"),
                AssetKind = new AssetKind(assetType),
                Flags = AssetFlags.SourceVirtual,
                AssetName = $"EMPTY_{assetType}",
                AssetFileName = "",
                Data = [],
                Game = game,
                Platform = platform
            };

            AssetHost host = Archive.CreateAssetHostForStorage(emptyRecord, game, platform, testBuild: false, out AssetError error);
            Assert.Equal(ErrorReason.NoError, error.reason);
            Assert.True(host.IsEvilHopBacked, $"Expected empty record for {assetType} ({game}) to create EvilHop-backed host.");
            Assert.Null(host.LegacyAsset);
            Assert.Null(host.LoadDiagnostic);

            AssetRecord serialized = host.ToAssetRecord(game, platform);
            Assert.NotNull(serialized.Data);
            Assert.NotEmpty(serialized.Data);

            // Round-trip through Archive.AddNewAssetHost + Save + Open.
            var archive = new Archive(platform, game, new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc), "2025-01-01", autoLayers: false, addDefaultAssets: false, subscriptions: false);
            int layer = archive.AddLayer(LayerType.Default);
            AssetHost added = archive.AddNewAssetHost(emptyRecord, layer);
            Assert.True(added.IsEvilHopBacked);

            string path = Path.Combine(tempRoot, $"empty_{assetType}_{game}.hip");
            archive.Save(path);
            var reopened = Archive.Open(path, new ArchiveOpenOptions
            {
                Subscriptions = false,
                Host = HeadlessArchiveHost.Instance,
                KnownGame = game,
                KnownPlatform = platform
            });
            Assert.Empty(reopened.Errors);
            Assert.True(reopened.Archive.GetHost(emptyRecord.AssetID).IsEvilHopBacked);
        }

        // 2. All 5 opted-in logic DynamicKinds produce valid default EvilHop-backed hosts when Data is empty.
        foreach (DynamicKind dynamicKind in EvilHopStoragePolicy.OptInDynamicKinds)
        {
            var (game, _) = FindSupportedDynamic(dynamicKind);
            Platform platform = Platform.GameCube;

            var emptyRecord = new AssetRecord
            {
                AssetID = new AssetID($"EMPTY_DYNA_{dynamicKind}"),
                AssetKind = AssetKind.FromDynamic(dynamicKind),
                Flags = AssetFlags.SourceVirtual,
                AssetName = $"EMPTY_DYNA_{dynamicKind}",
                AssetFileName = "",
                Data = [],
                Game = game,
                Platform = platform
            };

            AssetHost host = Archive.CreateAssetHostForStorage(emptyRecord, game, platform, testBuild: false, out AssetError error);
            Assert.Equal(ErrorReason.NoError, error.reason);
            Assert.True(host.IsEvilHopBacked, $"Expected empty record for DynamicKind.{dynamicKind} ({game}) to create EvilHop-backed host.");
            Assert.Null(host.LegacyAsset);
            Assert.Null(host.LoadDiagnostic);
            Assert.Equal(AssetKind.FromDynamic(dynamicKind), host.AssetKind);

            AssetRecord serialized = host.ToAssetRecord(game, platform);
            Assert.NotNull(serialized.Data);
            Assert.NotEmpty(serialized.Data);
        }

        // 3. Non-opted-in types and dynamics fall back cleanly to legacy storage when Data is empty.
        AssetKind[] excludedKinds =
        [
            new AssetKind(AssetType.SimpleObject),
            new AssetKind(AssetType.Cutscene),
            AssetKind.FromDynamic(DynamicKind.Pointer),
            AssetKind.JspInfo
        ];

        foreach (AssetKind kind in excludedKinds)
        {
            var emptyRecord = new AssetRecord
            {
                AssetID = new AssetID($"EMPTY_EXCL_{kind}"),
                AssetKind = kind,
                Flags = AssetFlags.SourceVirtual,
                AssetName = $"EMPTY_EXCL_{kind}",
                AssetFileName = "",
                Data = [],
                Game = GameVersion.BFBB,
                Platform = Platform.GameCube
            };

            AssetHost host = Archive.CreateAssetHostForStorage(emptyRecord, GameVersion.BFBB, Platform.GameCube, testBuild: false, out _);
            Assert.False(host.IsEvilHopBacked);
            Assert.NotNull(host.LegacyAsset);
        }
    }

    [Fact]
    public void ArchiveSubscriberAndSceneDescriptorFactory_HandleEvilHopPickupTablePickupTypesEnvironmentAndLightKit()
    {
        uint testPickHash = 0x51525354u;
        uint testPickModel = 0x61626364u;
        uint testTpikHash = 0x71727374u;
        uint testTpikModel = 0x81828384u;

        AssetTPIK.tpikEntries.Clear();
        try
        {
            var archive = new Archive(
                Platform.GameCube,
                GameVersion.BFBB,
                new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                "2025-01-01",
                autoLayers: false,
                addDefaultAssets: false,
                subscriptions: true,
                host: HeadlessArchiveHost.Instance);
            int layer = archive.AddLayer(LayerType.Default);

            // 1. PickupTable (BFBB) -> EvilHop-backed, ArchiveSubscriber registers pick entries, SceneDescriptorFactory creates descriptor.
            var evilPick = new PickupTableAsset
            {
                Id = new AssetId(new AssetID("WAVE1_PICK")),
                Name = "WAVE1_PICK"
            };
            evilPick.Entries.Add(new PickupTableAsset.Entry
            {
                PickupHash = testPickHash,
                PickupType = 1,
                PickupIndex = 0,
                Flags = 0,
                Quantity = 1,
                ModelId = new AssetId(testPickModel),
                AnimId = new AssetId(0u)
            });
            byte[] pickBytes = AssetCodec.Write(evilPick, Serializer.Create(GameVersion.BFBB, Platform.GameCube).Profile);
            AssetHost pickHost = archive.AddNewAssetHost(
                new AssetRecord("WAVE1_PICK", AssetType.PickupTable, AssetFlags.SourceVirtual, pickBytes, GameVersion.BFBB, Platform.GameCube),
                layer);

            Assert.True(pickHost.IsEvilHopBacked);
            Assert.Null(pickHost.LegacyAsset);
            Assert.True(SceneStateService.Default.TryGetPickupModel(testPickHash, out uint registeredPickModel));
            Assert.Equal(testPickModel, registeredPickModel);
            Assert.NotNull(SceneDescriptorFactory.Create(pickHost));

            // 2. Environment (BFBB) -> EvilHop-backed, SceneDescriptorFactory creates descriptor.
            var envHost = archive.AddNewAssetHost(
                new AssetRecord("WAVE1_ENV", AssetType.Environment, AssetFlags.SourceVirtual, [], GameVersion.BFBB, Platform.GameCube),
                layer);
            Assert.True(envHost.IsEvilHopBacked);
            Assert.Null(envHost.LegacyAsset);
            Assert.NotNull(SceneDescriptorFactory.Create(envHost));

            // 3. LightKit (BFBB) -> EvilHop-backed, SceneDescriptorFactory creates descriptor.
            var lkitHost = archive.AddNewAssetHost(
                new AssetRecord("WAVE1_LKIT", AssetType.LightKit, AssetFlags.SourceVirtual, [], GameVersion.BFBB, Platform.GameCube),
                layer);
            Assert.True(lkitHost.IsEvilHopBacked);
            Assert.Null(lkitHost.LegacyAsset);
            Assert.NotNull(SceneDescriptorFactory.Create(lkitHost));

            // Removing PickupTable unregisters its global pick entry cleanly.
            archive.RemoveAsset(pickHost.AssetID);
            Assert.False(SceneStateService.Default.TryGetPickupModel(testPickHash, out _));

            // 4. PickupTypes (Incredibles) -> EvilHop-backed, ArchiveSubscriber registers & unregisters AssetTPIK.tpikEntries.
            var incArchive = new Archive(
                Platform.GameCube,
                GameVersion.Incredibles,
                new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                "2025-01-01",
                autoLayers: false,
                addDefaultAssets: false,
                subscriptions: true,
                host: HeadlessArchiveHost.Instance);
            int incLayer = incArchive.AddLayer(LayerType.Default);

            var evilTpik = new PickupTypesAsset
            {
                Id = new AssetId(new AssetID("WAVE1_TPIK")),
                Name = "WAVE1_TPIK"
            };
            evilTpik.Entries.Add(new PickupTypesAsset.Entry
            {
                TypeHash = new AssetId(testTpikHash),
                ModelId = new AssetId(testTpikModel)
            });
            byte[] tpikBytes = AssetCodec.Write(evilTpik, Serializer.Create(GameVersion.Incredibles, Platform.GameCube).Profile);
            AssetHost tpikHost = incArchive.AddNewAssetHost(
                new AssetRecord("WAVE1_TPIK", AssetType.PickupTypes, AssetFlags.SourceVirtual, tpikBytes, GameVersion.Incredibles, Platform.GameCube),
                incLayer);

            Assert.True(tpikHost.IsEvilHopBacked);
            Assert.Null(tpikHost.LegacyAsset);
            Assert.True(AssetTPIK.tpikEntries.TryGetValue(testTpikHash, out EntryTPIK registeredTpik));
            Assert.Equal(testTpikModel, (uint)registeredTpik.Model);

            incArchive.RemoveAsset(tpikHost.AssetID);
            Assert.False(AssetTPIK.tpikEntries.ContainsKey(testTpikHash));
        }
        finally
        {
            AssetTPIK.tpikEntries.Clear();
        }
    }
}
