using EvilHop.Assets;
using EvilHop.Common;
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
using static EvilHop.Assets.Physical;
using EvilAsset = EvilHop.Assets.Asset;

namespace IndustrialParkTest.Assets;

public sealed class EvilHopEmbeddedSelfIdSyncTests : IDisposable
{
    private readonly string tempDir = Path.Combine(Path.GetTempPath(), "IndustrialParkSelfIdSyncTests_" + Guid.NewGuid().ToString("N"));

    public EvilHopEmbeddedSelfIdSyncTests()
    {
        Directory.CreateDirectory(tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(tempDir))
            Directory.Delete(tempDir, recursive: true);
    }

    private static readonly GameVersion[] AllGames =
    [
        GameVersion.N100F,
        GameVersion.BFBB,
        GameVersion.Incredibles,
        GameVersion.TSSM,
        GameVersion.ROTU,
        GameVersion.Ratatouille
    ];

    private static GameVersion FindSupportedGame(AssetType assetType) =>
        AllGames.First(g => AssetSupport.Of(assetType, g) == SupportState.Typed);

    private static Archive CreateArchive(
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.GameCube) =>
        new(
            platform,
            game,
            new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            "2026-01-01",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: HeadlessArchiveHost.Instance);

    private static EvilAsset DecodeEvilHop(AssetRecord record)
    {
        var profile = Serializer.Create(record.Game!.Value, record.Platform!.Value).Profile;
        var serializer = Serializer.Create(profile);
        var header = serializer.CreateBlock<EvilHop.Blocks.AssetHeader>();
        header.Id = record.AssetID;
        header.Type = record.AssetType;
        header.Size = (uint)(record.Data?.Length ?? 0);
        header.Flags = record.Flags;
        var debug = serializer.CreateBlock<EvilHop.Blocks.AssetDebug>();
        debug.Alignment = record.Alignment;
        debug.Name = record.AssetName ?? "";
        debug.FileName = record.AssetFileName ?? "";
        debug.Checksum = unchecked((uint)record.Checksum);
        header.Debug = debug;

        var decoded = AssetCodec.Read(record.Data ?? [], header, profile, out var diagnostic);
        Assert.Null(diagnostic);
        Assert.NotNull(decoded);
        return decoded;
    }

    private static AssetRecord MakeDefaultRecord(
        string name,
        AssetKind kind,
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.GameCube)
    {
        uint id = BKDRHash.Calculate(name);
        var emptyRecord = new AssetRecord
        {
            AssetID = id,
            AssetKind = kind,
            Flags = AssetService.AssetFlagsFromAssetType(kind, game, platform),
            AssetName = name,
            AssetFileName = "",
            Checksum = 0,
            Data = [],
            Game = game,
            Platform = platform,
            Alignment = 0,
            FileSize = 0
        };

        Assert.True(
            EvilHopStoragePolicy.TryCreateDefaultEvilHopRecord(emptyRecord, game, platform, out var populated),
            $"Expected TryCreateDefaultEvilHopRecord to succeed for {kind} ({game}/{platform}).");
        return populated;
    }

    [Fact]
    public void SyncAndAssetIdMutation_CoversAllEightEmbeddedSelfIdInterfaces()
    {
        uint initialId = 0x11110001u;
        uint updatedId = 0x22220002u;

        var platform = new PlatformAsset { Id = new AssetId(initialId), Name = "PLAT_SELF" };
        var duplicator = new DuplicatorAsset { Id = new AssetId(initialId), Name = "DUPC_SELF" };
        var enemySb = new EnemySBStandardDynamicAsset { Id = new AssetId(initialId), Name = "ENEMY_SELF" };
        enemySb.Physical.Version = 2;
        var soundInfo = new SoundInfoAsset { Id = new AssetId(initialId), Name = "SNDI_SELF" };
        var credits = new CreditsAsset { Id = new AssetId(initialId), Name = "CRDT_SELF" };
        var shrapnel = new ShrapnelAsset { Id = new AssetId(initialId), Name = "SHRP_SELF" };
        var surfaceMapper = new SurfaceMapperAsset { Id = new AssetId(initialId), Name = "MAPR_SELF" };
        var cutscene = new CutsceneAsset { Id = new AssetId(initialId), Name = "CSN_SELF" };

        var hosts = new[]
        {
            AssetHost.FromEvilHop(platform, GameVersion.BFBB, Platform.GameCube),
            AssetHost.FromEvilHop(duplicator, GameVersion.BFBB, Platform.GameCube),
            AssetHost.FromEvilHop(enemySb, GameVersion.TSSM, Platform.GameCube),
            AssetHost.FromEvilHop(soundInfo, GameVersion.BFBB, Platform.PlayStation2),
            AssetHost.FromEvilHop(credits, GameVersion.BFBB, Platform.GameCube),
            AssetHost.FromEvilHop(shrapnel, GameVersion.BFBB, Platform.GameCube),
            AssetHost.FromEvilHop(surfaceMapper, GameVersion.BFBB, Platform.GameCube),
            AssetHost.FromEvilHop(cutscene, GameVersion.BFBB, Platform.GameCube)
        };

        foreach (var host in hosts)
        {
            host.AssetID = updatedId;
            Assert.False(host.HasReference(updatedId), $"HasReference must exclude embedded self-ID on {host.EvilHopAsset.GetType().Name}.");
        }

        Assert.Equal(updatedId, platform.Physical.BaseId.Value);
        Assert.Equal(updatedId, duplicator.Physical.BaseId.Value);
        Assert.Equal(updatedId, duplicator.Physical.TemplateBaseId.Value);
        Assert.Equal(updatedId, enemySb.Physical.BaseId.Value);
        Assert.Equal(updatedId, enemySb.Physical.EntityBaseId.Value);
        Assert.Equal(updatedId, soundInfo.Physical.SoundInfoId.Value);
        Assert.Equal(updatedId, credits.Physical.CreditsId.Value);
        Assert.Equal(updatedId, shrapnel.Physical.ShrapnelId.Value);
        Assert.Equal(updatedId, surfaceMapper.Physical.SelfId.Value);
        Assert.Equal(updatedId, cutscene.Physical.AssetId.Value);
    }

    [Fact]
    public void FromRecord_And_ToAssetRecord_SynchronizeStaleEmbeddedSelfIds()
    {
        var originalRecord = MakeDefaultRecord("TRIG_ORIGINAL", new AssetKind(AssetType.Trigger));
        uint newId = BKDRHash.Calculate("TRIG_REASSIGNED");
        var reassignedRecord = originalRecord with
        {
            AssetID = newId,
            AssetName = "TRIG_REASSIGNED"
        };

        var host = AssetHost.FromRecord(reassignedRecord, preferEvilHop: true);
        Assert.True(host.TryGetEvilHopAsset<TriggerAsset>(out var trigger));
        Assert.Equal(newId, trigger.Physical.BaseId.Value);
        Assert.False(host.HasReference(newId));

        // Even if Physical.BaseId is manually dirtied before ToAssetRecord, ToAssetRecord syncs before AssetCodec.Write.
        trigger.Physical.BaseId = new AssetId(0xDEADBEEFu);
        var serialized = host.ToAssetRecord();
        var decoded = Assert.IsType<TriggerAsset>(DecodeEvilHop(serialized));
        Assert.Equal(newId, decoded.Physical.BaseId.Value);
    }

    [Fact]
    public void DuplicateAssetHosts_SynchronizesEmbeddedSelfIdsForAllSupportedInterfaces()
    {
        var duplicatorGame = FindSupportedGame(AssetType.Duplicator);
        var bfbbCases = new (string Name, AssetKind Kind, GameVersion Game, Platform Platform)[]
        {
            ("DUP_PLAT", new AssetKind(AssetType.Platform), GameVersion.BFBB, Platform.GameCube),
            ("DUP_DUPC", new AssetKind(AssetType.Duplicator), duplicatorGame, Platform.GameCube),
            ("DUP_ENEMY", AssetKind.FromDynamic(DynamicKind.EnemySBStandard), GameVersion.TSSM, Platform.GameCube),
            ("DUP_MAPR", new AssetKind(AssetType.SurfaceMapper), GameVersion.BFBB, Platform.GameCube),
            ("DUP_SHRP", new AssetKind(AssetType.Shrapnel), GameVersion.BFBB, Platform.GameCube),
            ("DUP_SNDI", new AssetKind(AssetType.SoundInfo), GameVersion.BFBB, Platform.PlayStation2),
            ("DUP_CRDT", new AssetKind(AssetType.Credits), GameVersion.BFBB, Platform.GameCube),
        };

        foreach (var (name, kind, game, platform) in bfbbCases)
        {
            var sourceRecord = MakeDefaultRecord(name, kind, game, platform);
            var sourceHost = AssetHost.FromRecord(sourceRecord, preferEvilHop: true);
            var existingIds = new HashSet<uint> { sourceHost.AssetID };

            var duplicated = AssetService.DuplicateAssetHosts(
                [sourceHost],
                _ => 0,
                existingIds.Contains,
                updateReferences: true).Single().host;

            Assert.NotEqual(sourceHost.AssetID, duplicated.AssetID);
            Assert.False(duplicated.HasReference(duplicated.AssetID));

            var savedRecord = duplicated.ToAssetRecord();
            var decoded = DecodeEvilHop(savedRecord);
            AssertEmbeddedSelfIdsMatch(decoded, duplicated.AssetID);
        }
    }

    [Fact]
    public void ClipboardToAssetHosts_PasteOnCollision_SynchronizesEmbeddedSelfIds()
    {
        var duplicatorGame = FindSupportedGame(AssetType.Duplicator);
        var archive = CreateArchive(duplicatorGame, Platform.GameCube);
        int layer = archive.AddLayer();

        var origRecord = MakeDefaultRecord("PASTE_DUPC", new AssetKind(AssetType.Duplicator), duplicatorGame, Platform.GameCube);
        var origHost = archive.AddNewAssetHost(origRecord, layer);

        var clipboard = AssetService.AssetHostsToClipboard([origHost], Platform.GameCube, null);
        var pastedHosts = AssetService.ClipboardToAssetHosts(
            Platform.GameCube,
            duplicatorGame,
            updateRefs: true,
            replaceExisting: false,
            archive.ContainsAsset,
            isTemplate: false,
            clipboard);

        var pasted = Assert.Single(pastedHosts);
        Assert.NotEqual(origHost.AssetID, pasted.AssetID);
        Assert.False(pasted.HasReference(pasted.AssetID));

        var decoded = Assert.IsType<DuplicatorAsset>(DecodeEvilHop(pasted.ToAssetRecord()));
        Assert.Equal(pasted.AssetID, decoded.Physical.BaseId.Value);
        Assert.Equal(pasted.AssetID, decoded.Physical.TemplateBaseId.Value);
    }

    [Fact]
    public void ImportAssetHosts_And_AddMultipleAssetHosts_OnCollision_SynchronizeEmbeddedSelfIds()
    {
        var archive = CreateArchive(GameVersion.BFBB, Platform.GameCube);
        int layer = archive.AddLayer();

        var origRecord = MakeDefaultRecord("COLLIDE_SHRP", new AssetKind(AssetType.Shrapnel));
        var origHost = archive.AddNewAssetHost(origRecord, layer);

        // 1. ImportAssetHosts collision (overwrite: false)
        var imported = Assert.Single(archive.ImportAssetHosts([origRecord], layer, overwrite: false));
        Assert.NotEqual(origHost.AssetID, imported.AssetID);
        var importedDecoded = Assert.IsType<ShrapnelAsset>(DecodeEvilHop(imported.ToAssetRecord()));
        Assert.Equal(imported.AssetID, importedDecoded.Physical.ShrapnelId.Value);
        Assert.False(imported.HasReference(imported.AssetID));

        // 2. AddMultipleAssetHosts collision (overwrite: false)
        var incomingHost = AssetHost.FromRecord(origRecord, preferEvilHop: true);
        var added = Assert.Single(archive.AddMultipleAssetHosts([incomingHost], layer, overwrite: false));
        Assert.NotEqual(origHost.AssetID, added.AssetID);
        Assert.NotEqual(imported.AssetID, added.AssetID);
        var addedDecoded = Assert.IsType<ShrapnelAsset>(DecodeEvilHop(added.ToAssetRecord()));
        Assert.Equal(added.AssetID, addedDecoded.Physical.ShrapnelId.Value);
        Assert.False(added.HasReference(added.AssetID));
    }

    [Fact]
    public void ApplyHeaderEditRecord_Rename_SynchronizesEmbeddedSelfIds()
    {
        var archive = CreateArchive(GameVersion.BFBB, Platform.GameCube);
        int layer = archive.AddLayer();

        var origRecord = MakeDefaultRecord("RENAME_MAPR", new AssetKind(AssetType.SurfaceMapper));
        var origHost = archive.AddNewAssetHost(origRecord, layer);

        uint newId = BKDRHash.Calculate("RENAME_MAPR_NEW");
        var editedRecord = origHost.ToAssetRecord() with
        {
            AssetID = newId,
            AssetName = "RENAME_MAPR_NEW"
        };

        var renamedHost = ArchiveEditor.ApplyHeaderEditRecord(
            archive,
            origHost.AssetID,
            layer,
            editedRecord,
            updateReferences: true,
            referenceArchives: [archive]);

        Assert.Equal(newId, renamedHost.AssetID);
        var decoded = Assert.IsType<SurfaceMapperAsset>(DecodeEvilHop(renamedHost.ToAssetRecord()));
        Assert.Equal(newId, decoded.Physical.SelfId.Value);
        Assert.False(renamedHost.HasReference(newId));
    }

    [Fact]
    public void ApplyBakeScaleLocal_SynchronizesEmbeddedSelfIdOnRenamedAsset()
    {
        var archive = CreateArchive(GameVersion.BFBB, Platform.GameCube);
        int layer = archive.AddLayer();

        var simpRecord = MakeDefaultRecord("SCALE_SIMP", new AssetKind(AssetType.SimpleObject));
        var simpHost = archive.AddNewAssetHost(simpRecord, layer);

        uint bakedId = ArchiveModelTransformer.ApplyBakeScaleLocal(archive, simpHost, new Vector3(2f, 2f, 2f));
        Assert.NotEqual(simpHost.AssetID, bakedId);

        Assert.True(archive.TryGetHost(bakedId, out var bakedHost));
        var decoded = Assert.IsType<SimpleObjectAsset>(DecodeEvilHop(bakedHost.ToAssetRecord()));
        Assert.Equal(bakedId, decoded.Physical.BaseId.Value);
        Assert.False(bakedHost.HasReference(bakedId));
    }

    [Fact]
    public void TryCreateDefaultEvilHopRecord_ProducesMatchingNonZeroEmbeddedSelfIds()
    {
        var duplicatorGame = FindSupportedGame(AssetType.Duplicator);
        var cases = new (string Name, AssetKind Kind, GameVersion Game, Platform Platform)[]
        {
            ("BLANK_TRIG", new AssetKind(AssetType.Trigger), GameVersion.BFBB, Platform.GameCube),
            ("BLANK_DUPC", new AssetKind(AssetType.Duplicator), duplicatorGame, Platform.GameCube),
            ("BLANK_ENEMY", AssetKind.FromDynamic(DynamicKind.EnemySBStandard), GameVersion.TSSM, Platform.GameCube),
            ("BLANK_MAPR", new AssetKind(AssetType.SurfaceMapper), GameVersion.BFBB, Platform.GameCube),
            ("BLANK_SHRP", new AssetKind(AssetType.Shrapnel), GameVersion.BFBB, Platform.GameCube),
            ("BLANK_CRDT", new AssetKind(AssetType.Credits), GameVersion.BFBB, Platform.GameCube),
            ("BLANK_SNDI", new AssetKind(AssetType.SoundInfo), GameVersion.BFBB, Platform.PlayStation2),
        };

        foreach (var (name, kind, game, platform) in cases)
        {
            var record = MakeDefaultRecord(name, kind, game, platform);
            Assert.NotEqual(0u, record.AssetID);

            var decoded = DecodeEvilHop(record);
            AssertEmbeddedSelfIdsMatch(decoded, record.AssetID);
        }
    }

    [Fact]
    public void TableAssetManager_DefaultSoundInfoAsset_PopulatesSoundInfoId()
    {
        var archive = CreateArchive(GameVersion.BFBB, Platform.PlayStation2);
        var sndiHost = archive.TableManager.GetSNDIHost(create: true);

        Assert.NotNull(sndiHost);
        Assert.True(sndiHost.IsEvilHopBacked);
        Assert.True(sndiHost.TryGetEvilHopAsset<SoundInfoAsset>(out var sndi));
        Assert.NotEqual(0u, sndiHost.AssetID);
        Assert.Equal(sndiHost.AssetID, sndi.Physical.SoundInfoId.Value);
        Assert.False(sndiHost.HasReference(sndiHost.AssetID));

        var decoded = Assert.IsType<SoundInfoAsset>(DecodeEvilHop(sndiHost.ToAssetRecord()));
        Assert.Equal(sndiHost.AssetID, decoded.Physical.SoundInfoId.Value);
    }

    [Fact]
    public void EvilHopContainerAdapter_SaveMutatedHost_WritesUpdatedEmbeddedSelfIdToArchiveBytes()
    {
        string hipPath = Path.Combine(tempDir, "mutated_self_id.hip");
        uint mutatedId = BKDRHash.Calculate("PLAT_MUTATED_SAVE");

        var archive = CreateArchive(GameVersion.BFBB, Platform.GameCube);
        int layer = archive.AddLayer();
        var record = MakeDefaultRecord("PLAT_INITIAL_SAVE", new AssetKind(AssetType.Platform));
        var host = archive.AddNewAssetHost(record, layer);

        // Re-key the host in place and persist through EvilHopContainerAdapter.
        var oldId = host.AssetID;
        archive.RemoveAsset(oldId, false);
        host.AssetName = "PLAT_MUTATED_SAVE";
        host.AssetID = mutatedId;
        archive.AddNewAssetHost(host, layer);

        // Also dirty BaseId directly on the EvilHop physical view to verify the container adapter syncs before commit.
        Assert.True(host.TryGetEvilHopAsset<PlatformAsset>(out var plat));
        plat.Physical.BaseId = new AssetId(0xBAD0BEEFu);

        archive.Save(hipPath);

        var loaded = ArchiveContainerAdapter.Default.Load(hipPath, GameVersion.BFBB);
        var savedRecord = Assert.Single(loaded.Assets, a => a.AssetID == mutatedId);
        var decoded = Assert.IsType<PlatformAsset>(DecodeEvilHop(savedRecord));
        Assert.Equal(mutatedId, decoded.Physical.BaseId.Value);
    }

    [Fact]
    public void EvilHopContainerAdapter_FallbackBranch_RestoresEmbeddedSelfIdsOnSharedBackingAsset()
    {
        var adapter = new EvilHopContainerAdapter();
        var package = ArchiveService.GeneratePackage(
            Platform.GameCube,
            GameVersion.BFBB,
            new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            "2026-01-01");

        uint firstId = BKDRHash.Calculate("SHARED_FIRST");
        uint secondId = BKDRHash.Calculate("SHARED_SECOND");

        var backingPlat = new PlatformAsset { Id = new AssetId(firstId), Name = "SHARED_FIRST" };
        backingPlat.Physical.BaseId = new AssetId(firstId);
        var firstHost = AssetHost.FromEvilHop(backingPlat, GameVersion.BFBB, Platform.GameCube);

        // Second host intentionally shares the same EvilHopAsset instance to force EvilHopContainerAdapter's fallback branch
        // with record.Data == null.
        var secondHost = AssetHost.FromEvilHop(backingPlat, GameVersion.BFBB, Platform.GameCube);
        var firstRecord = firstHost.ToAssetRecord();
        var secondRecord = firstRecord with
        {
            AssetID = secondId,
            AssetName = "SHARED_SECOND",
            Data = null
        };

        var container = new ArchiveContainer(
            GameVersion.BFBB,
            Platform.GameCube,
            package,
            [firstRecord, secondRecord],
            [new ArchiveLayerEntry { Type = LayerType.Default, AssetIds = [firstId, secondId] }])
        {
            AssetHosts = [firstHost, secondHost]
        };

        byte[] bytes = adapter.SaveToBytes(container);
        Assert.NotEmpty(bytes);
        // After SaveToBytes completes, the shared backing asset still holds firstId (not mutated by the fallback branch).
        Assert.Equal(firstId, backingPlat.Id.Value);
        Assert.Equal(firstId, backingPlat.Physical.BaseId.Value);
    }

    [Fact]
    public void ShippedArchiveCompatibility_PreservesShrapnelPrefixHashAndCreditsIdWhenUntouched()
    {
        // 1. Shrapnel with non-zero prefix hash ("CRATE" is a prefix of "CRATE_SHRAPNEL").
        const string shrpName = "CRATE_SHRAPNEL";
        uint shrpAssetId = BKDRHash.Calculate(shrpName);
        uint shrpPrefixId = BKDRHash.Calculate("CRATE");
        Assert.NotEqual(shrpAssetId, shrpPrefixId);

        var shrpAsset = new ShrapnelAsset { Id = new AssetId(shrpAssetId), Name = shrpName };
        shrpAsset.Physical.ShrapnelId = new AssetId(shrpPrefixId);
        var profile = Serializer.Create(GameVersion.BFBB, Platform.GameCube).Profile;
        byte[] shrpOriginalBytes = AssetCodec.Write(shrpAsset, profile);

        var shrpRecord = new AssetRecord
        {
            AssetID = shrpAssetId,
            AssetKind = new AssetKind(AssetType.Shrapnel),
            Flags = AssetFlags.SourceVirtual,
            AssetName = shrpName,
            AssetFileName = "",
            Checksum = 0,
            Data = shrpOriginalBytes,
            Game = GameVersion.BFBB,
            Platform = Platform.GameCube,
            Alignment = 0,
            FileSize = shrpOriginalBytes.Length
        };

        var shrpHost = AssetHost.FromRecord(shrpRecord, preferEvilHop: true);
        Assert.True(shrpHost.TryGetEvilHopAsset<ShrapnelAsset>(out var loadedShrp));
        Assert.Equal(shrpPrefixId, loadedShrp.Physical.ShrapnelId.Value);
        Assert.Equal(shrpOriginalBytes, shrpHost.ToAssetRecord().Data);

        // Mutating AssetHost.AssetID updates ShrapnelId to the new ID.
        uint newShrpId = BKDRHash.Calculate("CRATE_SHRAPNEL_RENAMED");
        shrpHost.AssetID = newShrpId;
        Assert.Equal(newShrpId, loadedShrp.Physical.ShrapnelId.Value);

        // 2. Credits with arbitrary non-zero CreditsId.
        const string crdtName = "GAME_CREDITS";
        uint crdtAssetId = BKDRHash.Calculate(crdtName);
        uint crdtEmbeddedId = 0x13572468u;
        var crdtAsset = new CreditsAsset { Id = new AssetId(crdtAssetId), Name = crdtName };
        crdtAsset.Physical.CreditsId = new AssetId(crdtEmbeddedId);
        byte[] crdtOriginalBytes = AssetCodec.Write(crdtAsset, profile);

        var crdtRecord = new AssetRecord
        {
            AssetID = crdtAssetId,
            AssetKind = new AssetKind(AssetType.Credits),
            Flags = AssetFlags.SourceVirtual,
            AssetName = crdtName,
            AssetFileName = "",
            Checksum = 0,
            Data = crdtOriginalBytes,
            Game = GameVersion.BFBB,
            Platform = Platform.GameCube,
            Alignment = 0,
            FileSize = crdtOriginalBytes.Length
        };

        var crdtHost = AssetHost.FromRecord(crdtRecord, preferEvilHop: true);
        Assert.True(crdtHost.TryGetEvilHopAsset<CreditsAsset>(out var loadedCrdt));
        Assert.Equal(crdtEmbeddedId, loadedCrdt.Physical.CreditsId.Value);
        Assert.Equal(crdtOriginalBytes, crdtHost.ToAssetRecord().Data);

        // Mutating AssetHost.AssetID updates CreditsId to the new ID.
        uint newCrdtId = BKDRHash.Calculate("GAME_CREDITS_RENAMED");
        crdtHost.AssetID = newCrdtId;
        Assert.Equal(newCrdtId, loadedCrdt.Physical.CreditsId.Value);
    }

    public static TheoryData<EvilAsset, GameVersion> AssetsWithShippedSelfIds => new()
    {
        { new EnemySBStandardDynamicAsset(), GameVersion.TSSM },
        { new EnemyIN2HumanoidDynamicAsset(), GameVersion.ROTU },
        { new EnemyRATSWaiterDynamicAsset(), GameVersion.Ratatouille },
        { new TrainCarDynamicAsset(), GameVersion.Incredibles },
        { new CarryingCarryableObjectDynamicAsset(), GameVersion.Ratatouille },
        { new CreditsAsset(), GameVersion.BFBB },
        { new SubtitlesAsset(), GameVersion.Incredibles },
    };

    [Theory]
    [MemberData(nameof(AssetsWithShippedSelfIds))]
    public void ToAssetRecord_WhenAnUneditedAssetHoldsAShippedSelfId_WritesTheSameBytes(EvilAsset asset, GameVersion game)
    {
        const uint id = 0x288395FAu;
        asset.Id = new AssetId(id);
        asset.Name = "SHIPPED";
        if (asset.Physical is IBaseAsset physical)
            physical.BaseId = new AssetId(asset is SubtitlesAsset ? 0xFA958328u : id);
        byte[] data = AssetCodec.Write(asset, Serializer.Create(game, Platform.GameCube).Profile);
        var record = new AssetRecord
        {
            AssetID = id,
            AssetKind = asset is DynamicAsset dynamic ? AssetKind.FromDynamic(dynamic.Kind) : new AssetKind(asset.Type),
            AssetName = "SHIPPED",
            AssetFileName = "",
            Data = data,
            Game = game,
            Platform = Platform.GameCube
        };
        var host = AssetHost.FromRecord(record);

        byte[] saved = host.ToAssetRecord().Data;

        Assert.True(host.IsEvilHopBacked);
        Assert.Equal(data, saved);
    }

    private static void AssertEmbeddedSelfIdsMatch(EvilAsset asset, uint expectedId)
    {
        var physical = asset.Physical;
        bool matchedAny = false;

        if (physical is IBaseAsset baseAsset)
        {
            Assert.Equal(expectedId, baseAsset.BaseId.Value);
            matchedAny = true;
        }
        if (physical is IDuplicatorAsset duplicatorAsset)
        {
            Assert.Equal(expectedId, duplicatorAsset.TemplateBaseId.Value);
            matchedAny = true;
        }
        if (physical is IEnemySBDynamicAsset enemySbAsset)
        {
            Assert.Equal(expectedId, enemySbAsset.EntityBaseId.Value);
            matchedAny = true;
        }
        if (physical is IEnemyIN2DynamicAsset enemyIn2Asset)
        {
            Assert.Equal(expectedId, enemyIn2Asset.EntityBaseId.Value);
            matchedAny = true;
        }
        if (physical is IEnemyRATSDynamicAsset enemyRatsAsset)
        {
            Assert.Equal(expectedId, enemyRatsAsset.EntityBaseId.Value);
            matchedAny = true;
        }
        if (physical is ISoundInfoAsset soundInfoAsset)
        {
            Assert.Equal(expectedId, soundInfoAsset.SoundInfoId.Value);
            matchedAny = true;
        }
        if (physical is ICreditsAsset creditsAsset)
        {
            Assert.Equal(expectedId, creditsAsset.CreditsId.Value);
            matchedAny = true;
        }
        if (physical is IShrapnelAsset shrapnelAsset)
        {
            Assert.Equal(expectedId, shrapnelAsset.ShrapnelId.Value);
            matchedAny = true;
        }
        if (physical is ISurfaceMapperAsset surfaceMapperAsset)
        {
            Assert.Equal(expectedId, surfaceMapperAsset.SelfId.Value);
            matchedAny = true;
        }
        if (physical is ICutsceneHeader cutsceneHeader)
        {
            Assert.Equal(expectedId, cutsceneHeader.AssetId.Value);
            matchedAny = true;
        }

        Assert.True(matchedAny, $"Expected {asset.GetType().Name}.Physical to implement at least one embedded self-ID interface.");
    }
}
