using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using Xunit;

namespace IndustrialParkTest;

public class TableManagerTableAccessTests
{
    private static Archive CreateHeadlessArchive(GameVersion game = GameVersion.BFBB, Platform platform = Platform.GameCube)
    {
        var archive = new Archive(
            platform,
            game,
            DateTime.UnixEpoch,
            "TABLE_ACCESS_TEST",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: HeadlessArchiveHost.Instance);
        archive.AddLayer(LayerType.Default);
        return archive;
    }

    [Fact]
    public void Adapters_ThrowOnNullDelegate_AndHandleNullTableManagerGracefully()
    {
        Assert.Throws<ArgumentNullException>(() => new TableManagerPiptAccess(null));
        Assert.Throws<ArgumentNullException>(() => new TableManagerLodtAccess(null));
        Assert.Throws<ArgumentNullException>(() => new TableManagerCollAccess(null));
        Assert.Throws<ArgumentNullException>(() => new TableManagerShdwAccess(null));

        Func<TableAssetManager> nullManager = () => null;

        var pipt = new TableManagerPiptAccess(nullManager);
        Assert.Empty(pipt.GetEntriesForModel(0x1000u));
        pipt.AddEntry(PipeInfo.Create(GameVersion.BFBB));
        pipt.ReplaceEntriesForModel(0x1000u, []);
        pipt.NotifyChanged(true);

        var lodt = new TableManagerLodtAccess(nullManager);
        Assert.False(lodt.HasTable);
        Assert.Null(lodt.FindEntry(0x1000u));
        lodt.AddOrUpdateEntry(new EntryLODT(GameVersion.BFBB) { BaseModel = 0x1000u }, createTableIfMissing: true);
        lodt.RemoveEntry(0x1000u);
        lodt.NotifyChanged(false);

        var coll = new TableManagerCollAccess(nullManager);
        Assert.False(coll.HasTable);
        Assert.Null(coll.FindEntry(0x1000u));
        coll.AddOrUpdateEntry(new EntryCOLL { Model = 0x1000u }, createTableIfMissing: true);
        coll.RemoveEntry(0x1000u);
        coll.NotifyChanged(false);

        var shdw = new TableManagerShdwAccess(nullManager);
        Assert.False(shdw.HasTable);
        Assert.Null(shdw.FindEntry(0x1000u));
        shdw.AddOrUpdateEntry(new EntrySHDW { Model = 0x1000u }, createTableIfMissing: true);
        shdw.RemoveEntry(0x1000u);
        shdw.NotifyChanged(false);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SingleEntryTableAccessBase_LodtCollShdw_SupportsCreateLookupDeduplicateRemoveAndNotify(bool useEvilHop)
    {
        const uint modelA = 0xAA000001u;
        const uint modelB = 0xAA000002u;

        var archive = CreateHeadlessArchive(GameVersion.BFBB, Platform.GameCube);
        if (!useEvilHop)
        {
            var legacyLodt = new AssetLODT("legacy_lodt");
            legacyLodt.SetGame(GameVersion.BFBB);
            var legacyColl = new AssetCOLL("legacy_coll");
            legacyColl.SetGame(GameVersion.BFBB);
            var legacyShdw = new AssetSHDW("legacy_shdw");
            legacyShdw.SetGame(GameVersion.BFBB);

            archive.AddNewAssetHost(AssetHost.FromLegacy(legacyLodt, archive.Platform), 0);
            archive.AddNewAssetHost(AssetHost.FromLegacy(legacyColl, archive.Platform), 0);
            archive.AddNewAssetHost(AssetHost.FromLegacy(legacyShdw, archive.Platform), 0);
        }

        // LODT
        var lodtAccess = new TableManagerLodtAccess(() => archive.TableManager);
        Assert.Equal(!useEvilHop, lodtAccess.HasTable);
        if (useEvilHop)
        {
            // createTableIfMissing: false must not create a missing table.
            lodtAccess.AddOrUpdateEntry(new EntryLODT(GameVersion.BFBB) { BaseModel = modelA, MaxDistance = 100f }, createTableIfMissing: false);
            Assert.False(lodtAccess.HasTable);
        }

        lodtAccess.AddOrUpdateEntry(new EntryLODT(GameVersion.BFBB) { BaseModel = modelA, MaxDistance = 120f }, createTableIfMissing: true);
        lodtAccess.AddOrUpdateEntry(new EntryLODT(GameVersion.BFBB) { BaseModel = modelB, MaxDistance = 240f }, createTableIfMissing: false);
        Assert.True(lodtAccess.HasTable);

        AssetHost lodtHost = archive.TableManager.GetLODTHost(false);
        Assert.Equal(useEvilHop, lodtHost.IsEvilHopBacked);

        if (useEvilHop && lodtHost.TryGetEvilHopAsset(out LODTableAsset evilLodt))
        {
            // Inject duplicate modelA entry to verify shared reverse-loop removal cleans all duplicates.
            evilLodt.Entries.Add(new LODTableAsset.Entry { BaseModelId = new AssetId(modelA), NoRenderDistance = 999f });
        }

        lodtAccess.AddOrUpdateEntry(new EntryLODT(GameVersion.BFBB) { BaseModel = modelA, MaxDistance = 360f }, createTableIfMissing: false);
        Assert.Equal(360f, (float)lodtAccess.FindEntry(modelA).MaxDistance);
        Assert.Equal(240f, (float)lodtAccess.FindEntry(modelB).MaxDistance);

        var lodtNotifies = new List<bool>();
        lodtHost.AssetPropertyChanged += hard => lodtNotifies.Add(hard);
        lodtAccess.NotifyChanged(false);
        lodtAccess.NotifyChanged(true);
        Assert.Equal([false, true], lodtNotifies);

        lodtAccess.RemoveEntry(modelA);
        Assert.Null(lodtAccess.FindEntry(modelA));
        Assert.NotNull(lodtAccess.FindEntry(modelB));

        // COLL
        var collAccess = new TableManagerCollAccess(() => archive.TableManager);
        collAccess.AddOrUpdateEntry(new EntryCOLL { Model = modelA, CollisionModel = 0xC001u, CameraCollisionModel = 0xC002u }, createTableIfMissing: true);
        AssetHost collHost = archive.TableManager.GetCOLLHost(false);
        Assert.Equal(useEvilHop, collHost.IsEvilHopBacked);
        Assert.Equal(0xC001u, (uint)collAccess.FindEntry(modelA).CollisionModel);
        Assert.Equal(0xC002u, (uint)collAccess.FindEntry(modelA).CameraCollisionModel);

        collAccess.AddOrUpdateEntry(new EntryCOLL { Model = modelA, CollisionModel = 0xC003u, CameraCollisionModel = 0xC004u }, createTableIfMissing: false);
        Assert.Equal(0xC003u, (uint)collAccess.FindEntry(modelA).CollisionModel);
        collAccess.RemoveEntry(modelA);
        Assert.Null(collAccess.FindEntry(modelA));

        // SHDW
        var shdwAccess = new TableManagerShdwAccess(() => archive.TableManager);
        shdwAccess.AddOrUpdateEntry(new EntrySHDW { Model = modelA, ShadowModel = 0x5001u, Unknown = -3 }, createTableIfMissing: true);
        AssetHost shdwHost = archive.TableManager.GetSHDWHost(false);
        Assert.Equal(useEvilHop, shdwHost.IsEvilHopBacked);

        EntrySHDW foundShdw = shdwAccess.FindEntry(modelA);
        Assert.NotNull(foundShdw);
        Assert.Equal(0x5001u, (uint)foundShdw.ShadowModel);
        Assert.Equal(-3, foundShdw.Unknown);

        shdwAccess.RemoveEntry(modelA);
        Assert.Null(shdwAccess.FindEntry(modelA));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TableManagerPiptAccess_ReplacesOnlyTargetModelEntriesAndNotifies(bool useEvilHop)
    {
        const uint modelA = 0xBB000001u;
        const uint modelB = 0xBB000002u;

        var archive = CreateHeadlessArchive(GameVersion.Incredibles, Platform.GameCube);
        if (!useEvilHop)
        {
            var legacyPipt = new AssetPIPT("legacy_pipt");
            legacyPipt.SetGame(GameVersion.Incredibles);
            archive.AddNewAssetHost(AssetHost.FromLegacy(legacyPipt, archive.Platform), 0);
        }

        var piptAccess = new TableManagerPiptAccess(() => archive.TableManager);

        PipeInfo a1 = PipeInfo.Create(GameVersion.Incredibles);
        a1.Model = modelA;
        a1.LightingMode = LightingMode.Prelight;
        ((PipeInfoMovie)a1).AlphaDiscard = 10;

        PipeInfo a2 = PipeInfo.Create(GameVersion.Incredibles);
        a2.Model = modelA;
        ((PipeInfoMovie)a2).AlphaDiscard = 20;

        PipeInfo b1 = PipeInfo.Create(GameVersion.Incredibles);
        b1.Model = modelB;
        ((PipeInfoMovie)b1).AlphaDiscard = 30;

        piptAccess.AddEntry(a1);
        piptAccess.AddEntry(a2);
        piptAccess.AddEntry(b1);

        AssetHost piptHost = archive.TableManager.GetPIPTHost(false);
        Assert.Equal(useEvilHop, piptHost.IsEvilHopBacked);
        Assert.Equal(2, piptAccess.GetEntriesForModel(modelA).Count);
        Assert.Single(piptAccess.GetEntriesForModel(modelB));

        // Replace modelA's two entries with one new entry while leaving modelB untouched.
        PipeInfo aReplacement = PipeInfo.Create(GameVersion.Incredibles);
        aReplacement.Model = modelA;
        ((PipeInfoMovie)aReplacement).AlphaDiscard = 99;
        piptAccess.ReplaceEntriesForModel(modelA, [aReplacement]);

        IReadOnlyList<PipeInfo> updatedA = piptAccess.GetEntriesForModel(modelA);
        Assert.Single(updatedA);
        Assert.Equal((byte)99, ((PipeInfoMovie)updatedA[0]).AlphaDiscard);

        IReadOnlyList<PipeInfo> preservedB = piptAccess.GetEntriesForModel(modelB);
        Assert.Single(preservedB);
        Assert.Equal((byte)30, ((PipeInfoMovie)preservedB[0]).AlphaDiscard);

        var notifies = new List<bool>();
        piptHost.AssetPropertyChanged += hard => notifies.Add(hard);
        piptAccess.NotifyChanged(true);
        Assert.Equal([true], notifies);
    }
}
