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
        Assert.Equal(82, EvilHopStoragePolicy.OptInAssetTypes.Count);
        Assert.Equal(124, EvilHopStoragePolicy.OptInDynamicKinds.Count);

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

        // Non-opted-in dynamics remain excluded.
        var excludedDynaRecord = new AssetRecord("EXCLUDED_RUMBLEBOX", AssetKind.FromDynamic(DynamicKind.EffectRumbleBoxEmitter), AssetFlags.SourceVirtual, [1, 2, 3, 4], GameVersion.BFBB, Platform.GameCube);
        Assert.False(EvilHopStoragePolicy.ShouldStoreAsEvilHop(excludedDynaRecord, GameVersion.BFBB, Platform.GameCube));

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

        // Wave 2 opted-in rendered template (Box_Trigger) routes to EvilHop storage.
        TemplateHostPlacementResult triggerPlacement = coordinator.PrepareTemplatePlacementHosts(
            AssetTemplate.Box_Trigger,
            Vector3.Zero,
            autoLayers: false,
            selectedLayerIndex: layer,
            GameVersion.BFBB,
            Platform.GameCube,
            archive.ContainsAsset);
        Assert.True(triggerPlacement.Succeeded);
        AssetHost triggerHost = Assert.Single(archive.AddMultipleAssetHosts(triggerPlacement.Hosts, layer, overwrite: false));
        Assert.True(triggerHost.IsEvilHopBacked);
        Assert.Null(triggerHost.LegacyAsset);

        // Passing legacy-wrapped opted-in assets directly to Archive.AddMultipleAssetHosts also upgrades them to EvilHop.
        var legacyScript = new AssetSCRP("UPGRADED_LEGACY_SCRP") { ScriptStartTime = 12f };
        legacyScript.SetGame(GameVersion.BFBB);
        var upgradedHosts = archive.AddMultipleAssetHosts([AssetHost.FromLegacy(legacyScript, Platform.GameCube)], layer, overwrite: false);
        AssetHost upgraded = Assert.Single(upgradedHosts);
        Assert.True(upgraded.IsEvilHopBacked);
        Assert.Null(upgraded.LegacyAsset);
        Assert.Equal(12f, Assert.IsType<ScriptAsset>(upgraded.EvilHopAsset).ScaleFactor);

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
        // All BFBB-supported templates (including AssetTemplate.Flythrough's opted-in FlyAsset companion)
        // round-trip with zero errors; AssetTemplate.Gust and AssetTemplate.Destructible are Untyped in BFBB
        // and fall back to AssetGeneric after AssetGUST and AssetDEST retirement.
        Assert.All(reopened.Errors, error =>
        {
            string message = error.ToString();
            Assert.True(
                message.Contains("(Gust) (Unsupported)") || message.Contains("(Destructible) (Unsupported)"),
                $"Unexpected reopen error: {message}");
        });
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

            AssetHost host = Archive.CreateDefaultAssetHost(emptyRecord, game, platform, out AssetError error);
            Assert.Equal(ErrorReason.NoError, error.reason);
            Assert.True(host.IsEvilHopBacked, $"Expected empty record for {assetType} ({game}) to create EvilHop-backed host.");
            Assert.Null(host.LegacyAsset);
            Assert.Null(host.LoadDiagnostic);

            AssetRecord serialized = host.ToAssetRecord(game, platform);
            Assert.NotNull(serialized.Data);
            Assert.NotEmpty(serialized.Data);

            // Round-trip through Archive.CreateDefaultAssetHost + Archive.AddNewAssetHost + Save + Open.
            var archive = new Archive(platform, game, new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc), "2025-01-01", autoLayers: false, addDefaultAssets: false, subscriptions: false);
            int layer = archive.AddLayer(LayerType.Default);
            AssetHost added = archive.AddNewAssetHost(archive.CreateDefaultAssetHost(emptyRecord, out _), layer);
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

            AssetHost host = Archive.CreateDefaultAssetHost(emptyRecord, game, platform, out AssetError error);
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
            new AssetKind(AssetType.Cutscene),
            new AssetKind(AssetType.RawImage),
            AssetKind.FromDynamic(DynamicKind.EffectRumbleBoxEmitter),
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

            AssetHost host = Archive.CreateDefaultAssetHost(emptyRecord, GameVersion.BFBB, Platform.GameCube, out _);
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
                archive.CreateDefaultAssetHost(
                    new AssetRecord("WAVE1_ENV", AssetType.Environment, AssetFlags.SourceVirtual, [], GameVersion.BFBB, Platform.GameCube),
                    out _),
                layer);
            Assert.True(envHost.IsEvilHopBacked);
            Assert.Null(envHost.LegacyAsset);
            Assert.NotNull(SceneDescriptorFactory.Create(envHost));

            // 3. LightKit (BFBB) -> EvilHop-backed, SceneDescriptorFactory creates descriptor.
            var lkitHost = archive.AddNewAssetHost(
                archive.CreateDefaultAssetHost(
                    new AssetRecord("WAVE1_LKIT", AssetType.LightKit, AssetFlags.SourceVirtual, [], GameVersion.BFBB, Platform.GameCube),
                    out _),
                layer);
            Assert.True(lkitHost.IsEvilHopBacked);
            Assert.Null(lkitHost.LegacyAsset);
            Assert.NotNull(SceneDescriptorFactory.Create(lkitHost));

            // Removing PickupTable unregisters its global pick entry cleanly.
            archive.RemoveAsset(pickHost.AssetID);
            Assert.False(SceneStateService.Default.TryGetPickupModel(testPickHash, out _));

            // 4. PickupTypes (Incredibles) -> EvilHop-backed, ArchiveSubscriber registers & unregisters SceneStateService.Default pickup types.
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
            Assert.True(SceneStateService.Default.TryGetPickupType(testTpikHash, out PickupTypeRenderEntry registeredTpik));
            Assert.Equal(testTpikModel, registeredTpik.ModelAssetId);
            Assert.False(AssetTPIK.tpikEntries.ContainsKey(testTpikHash));

            incArchive.RemoveAsset(tpikHost.AssetID);
            Assert.False(SceneStateService.Default.TryGetPickupType(testTpikHash, out _));
        }
        finally
        {
            AssetTPIK.tpikEntries.Clear();
        }
    }

    [Fact]
    public void CreateAssetHostForStorage_EmptyOrNullData_PreservesNoDataForOptInTypesAndDynamics_AndKeepsGameCubeSoundHandling()
    {
        // Null and 0-byte records for opted-in AssetTypes must route to legacy AssetGeneric with ErrorReason.NoData.
        foreach (byte[] payload in new byte[][] { null, [] })
        {
            var optInRecord = new AssetRecord
            {
                AssetID = new AssetID("EMPTY_CNTR"),
                AssetKind = new AssetKind(AssetType.Counter),
                Flags = AssetFlags.SourceVirtual,
                AssetName = "EMPTY_CNTR",
                AssetFileName = "",
                Data = payload,
                Game = GameVersion.BFBB,
                Platform = Platform.GameCube
            };

            AssetHost host = Archive.CreateAssetHostForStorage(optInRecord, GameVersion.BFBB, Platform.GameCube, testBuild: false, out AssetError error);
            Assert.Equal(ErrorReason.NoData, error.reason);
            Assert.False(host.IsEvilHopBacked);
            Assert.IsType<AssetGeneric>(host.LegacyAsset);
            Assert.Empty(host.ToAssetRecord(GameVersion.BFBB, Platform.GameCube).Data);

            var dynaRecord = new AssetRecord
            {
                AssetID = new AssetID("EMPTY_TASKBOX"),
                AssetKind = AssetKind.FromDynamic(DynamicKind.TaskBox),
                Flags = AssetFlags.SourceVirtual,
                AssetName = "EMPTY_TASKBOX",
                AssetFileName = "",
                Data = payload,
                Game = GameVersion.BFBB,
                Platform = Platform.GameCube
            };

            AssetHost dynaHost = Archive.CreateAssetHostForStorage(dynaRecord, GameVersion.BFBB, Platform.GameCube, testBuild: false, out AssetError dynaError);
            Assert.Equal(ErrorReason.NoData, dynaError.reason);
            Assert.False(dynaHost.IsEvilHopBacked);
            Assert.IsType<AssetGeneric>(dynaHost.LegacyAsset);
            Assert.Empty(dynaHost.ToAssetRecord(GameVersion.BFBB, Platform.GameCube).Data);
        }

        // Guardrail: 0-byte GameCube sound assets on Incredibles and later remain AssetSound without ErrorReason.NoData.
        var gcnSoundRecord = new AssetRecord
        {
            AssetID = new AssetID("EMPTY_GCN_SND"),
            AssetKind = new AssetKind(AssetType.Sound),
            Flags = AssetFlags.SourceVirtual,
            AssetName = "EMPTY_GCN_SND",
            AssetFileName = "",
            Data = [],
            Game = GameVersion.Incredibles,
            Platform = Platform.GameCube
        };
        AssetHost soundHost = Archive.CreateAssetHostForStorage(gcnSoundRecord, GameVersion.Incredibles, Platform.GameCube, testBuild: false, out AssetError soundError);
        Assert.Equal(ErrorReason.NoError, soundError.reason);
        Assert.False(soundHost.IsEvilHopBacked);
        Assert.IsType<AssetSound>(soundHost.LegacyAsset);
    }

    [Fact]
    public void ArchiveOpen_ZeroByteOptInAssets_PreserveAssetGenericNoDataAndRoundTripAsZeroBytes()
    {
        var archive = new Archive(
            Platform.GameCube,
            GameVersion.BFBB,
            new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            "2025-01-01",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: HeadlessArchiveHost.Instance);
        int layer = archive.AddLayer(LayerType.Default);

        var emptyTimerRecord = new AssetRecord("ZERO_TIMR", AssetType.Timer, AssetFlags.SourceVirtual, [], GameVersion.BFBB, Platform.GameCube);
        var emptyCounterRecord = new AssetRecord("ZERO_CNTR", AssetType.Counter, AssetFlags.SourceVirtual, [], GameVersion.BFBB, Platform.GameCube);

        AssetHost addedTimer = archive.AddNewAssetHost(emptyTimerRecord, layer);
        AssetHost addedCounter = archive.AddNewAssetHost(emptyCounterRecord, layer);
        Assert.False(addedTimer.IsEvilHopBacked);
        Assert.False(addedCounter.IsEvilHopBacked);
        Assert.IsType<AssetGeneric>(addedTimer.LegacyAsset);
        Assert.IsType<AssetGeneric>(addedCounter.LegacyAsset);

        string hipPath = Path.Combine(tempRoot, "zero_byte_optin.hip");
        archive.Save(hipPath);

        ArchiveOpenResult opened = Archive.Open(hipPath, new ArchiveOpenOptions
        {
            Subscriptions = false,
            Host = HeadlessArchiveHost.Instance,
            KnownGame = GameVersion.BFBB,
            KnownPlatform = Platform.GameCube
        });

        Assert.Contains(opened.Errors, e => e.assetID == emptyTimerRecord.AssetID && e.reason == ErrorReason.NoData);
        Assert.Contains(opened.Errors, e => e.assetID == emptyCounterRecord.AssetID && e.reason == ErrorReason.NoData);

        AssetHost reopenedTimer = opened.Archive.GetHost(emptyTimerRecord.AssetID);
        AssetHost reopenedCounter = opened.Archive.GetHost(emptyCounterRecord.AssetID);
        Assert.False(reopenedTimer.IsEvilHopBacked);
        Assert.False(reopenedCounter.IsEvilHopBacked);
        Assert.IsType<AssetGeneric>(reopenedTimer.LegacyAsset);
        Assert.IsType<AssetGeneric>(reopenedCounter.LegacyAsset);
        Assert.Empty(reopenedTimer.ToAssetRecord(GameVersion.BFBB, Platform.GameCube).Data);
        Assert.Empty(reopenedCounter.ToAssetRecord(GameVersion.BFBB, Platform.GameCube).Data);

        string resavedPath = Path.Combine(tempRoot, "zero_byte_optin_resaved.hip");
        opened.Archive.Save(resavedPath);

        ArchiveContainer resavedContainer = ArchiveContainerAdapter.Default.Load(resavedPath, knownGame: GameVersion.BFBB);
        Assert.Empty(Assert.Single(resavedContainer.Assets, a => a.AssetID == emptyTimerRecord.AssetID).Data);
        Assert.Empty(Assert.Single(resavedContainer.Assets, a => a.AssetID == emptyCounterRecord.AssetID).Data);
    }
}
