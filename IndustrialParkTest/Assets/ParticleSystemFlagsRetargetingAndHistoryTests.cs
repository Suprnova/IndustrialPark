using EvilHop.Assets;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Undo;
using System;
using System.Linq;
using System.Runtime.CompilerServices;
using Xunit;
using EvilAssetId = EvilHop.Common.AssetId;

namespace IndustrialParkTest.Assets;

public sealed class ParticleSystemFlagsRetargetingAndHistoryTests
{
    private const ParticleSystemAsset.Behavior WideFlags = (ParticleSystemAsset.Behavior)0x00000101u;
    private const ParticleSystemAsset.Behavior ValidByteFlags = (ParticleSystemAsset.Behavior)0x000000FFu;

    private static Archive CreateHeadlessArchive(
        GameVersion game,
        Platform platform,
        IArchiveHost host = null,
        bool autoLayers = false)
    {
        var archive = new Archive(
            platform,
            game,
            new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            "2026-01-01",
            autoLayers: autoLayers,
            addDefaultAssets: false,
            subscriptions: false,
            host: host ?? HeadlessArchiveHost.Instance);
        if (!autoLayers)
            archive.AddLayer(LayerType.Default);
        return archive;
    }

    private static ArchiveEditor CreateStubEditorToken() =>
        (ArchiveEditor)RuntimeHelpers.GetUninitializedObject(typeof(ArchiveEditor));

    private static AssetHost CreateParticleSystemHost(
        uint assetId,
        string name,
        ParticleSystemAsset.Behavior flags,
        GameVersion game,
        Platform platform)
    {
        var pars = new ParticleSystemAsset
        {
            Id = new EvilAssetId(assetId),
            Name = name,
            Flags = flags
        };
        return AssetHost.FromEvilHop(pars, game, platform);
    }

    private static AssetHost CreateTimerHost(uint assetId, string name, float seconds, GameVersion game, Platform platform)
    {
        var timer = new TimerAsset
        {
            Id = new EvilAssetId(assetId),
            Name = name,
            Seconds = seconds
        };
        return AssetHost.FromEvilHop(timer, game, platform);
    }

    private sealed class HeadlessUndoHost(UndoBuffer undoBuffer) : IUndoTransactionHost
    {
        public object GetTransactionOwner(IndustrialPark.Assets.Asset asset) => null;
        public object GetTransactionOwner(AssetHost host) => null;
        public void BeginTransaction(object owner) => undoBuffer.BeginTransaction(owner as ArchiveEditor);
        public void EndTransaction(object owner) => undoBuffer.EndTransaction(owner as ArchiveEditor);
        public void AddActionToTransaction(object owner, IReversibleAction action) => undoBuffer.AddActionToTransaction(owner as ArchiveEditor, action);
    }

    [Theory]
    [InlineData(GameVersion.BFBB)]
    [InlineData(GameVersion.N100F)]
    public void GetUnconvertableAssetHosts_And_PrepareEditPack_ReportWideParticleSystemFlags_ForSingleByteTargetGames(GameVersion targetGame)
    {
        using var archive = CreateHeadlessArchive(GameVersion.TSSM, Platform.GameCube);

        var wideHost = CreateParticleSystemHost(0x76000001u, "PARS_WIDE", WideFlags, GameVersion.TSSM, Platform.GameCube);
        var validHost = CreateParticleSystemHost(0x76000002u, "PARS_VALID", ValidByteFlags, GameVersion.TSSM, Platform.GameCube);
        archive.AddNewAssetHost(wideHost, 0);
        archive.AddNewAssetHost(validHost, 0);

        // Without targetGame, wide flags are not reported.
        Assert.Empty(AssetService.GetUnconvertableAssetHosts(archive.Hosts));

        // Direct check reports only the wide-flag particle system with validation details.
        var directReport = AssetService.GetUnconvertableAssetHosts(archive.Hosts, targetGame).ToArray();
        string directEntry = Assert.Single(directReport);
        Assert.Contains("PARS_WIDE", directEntry);
        Assert.Contains("0x00000101", directEntry);
        Assert.Contains("0xFF", directEntry);
        Assert.Contains(targetGame.ToString(), directEntry);

        // ArchivePackConverter.PrepareEditPack produces the same report and ApplyPreparedEditPack keeps the host in memory.
        var targetHeader = new ArchiveHeaderEditResult(
            Platform.GameCube,
            targetGame,
            DateTime.UnixEpoch,
            "CONVERTED");
        var snapshot = archive.Transformer.CaptureEditPackSnapshot(targetHeader);
        var prepared = ArchivePackConverter.PrepareEditPack(snapshot);

        string preparedEntry = Assert.Single(prepared.Unconvertable);
        Assert.Contains("PARS_WIDE", preparedEntry);
        Assert.Contains("0x00000101", preparedEntry);

        archive.Transformer.ApplyPreparedEditPack(prepared);
        Assert.True(archive.TryGetHost(wideHost.AssetID, out var retainedHost));
        Assert.Same(wideHost, retainedHost);
        Assert.Equal(targetGame, retainedHost.Game);
    }

    [Theory]
    [InlineData(GameVersion.TSSM)]
    [InlineData(GameVersion.ROTU)]
    [InlineData(GameVersion.Ratatouille)]
    public void GetUnconvertableAssetHosts_DoesNotReportWideParticleSystemFlags_ForWideFlagTargetGames(GameVersion targetGame)
    {
        using var archive = CreateHeadlessArchive(GameVersion.TSSM, Platform.GameCube);

        var wideHost = CreateParticleSystemHost(0x76000003u, "PARS_WIDE_OK", WideFlags, GameVersion.TSSM, Platform.GameCube);
        archive.AddNewAssetHost(wideHost, 0);

        Assert.Empty(AssetService.GetUnconvertableAssetHosts(archive.Hosts, targetGame));
    }

    [Theory]
    [InlineData(GameVersion.BFBB)]
    [InlineData(GameVersion.N100F)]
    public void AssetHistoryManager_HandlesOverflowAndNotSupported_AcrossRefreshAddAndFlush(GameVersion targetGame)
    {
        using var archive = CreateHeadlessArchive(GameVersion.TSSM, Platform.GameCube);

        var wideParsHost = CreateParticleSystemHost(0x76000010u, "PARS_WIDE_HIST", WideFlags, GameVersion.TSSM, Platform.GameCube);
        var validParsHost = CreateParticleSystemHost(0x76000011u, "PARS_VALID_HIST", ValidByteFlags, GameVersion.TSSM, Platform.GameCube);
        var timerHost = CreateTimerHost(0x76000012u, "TIMER_HIST", 10.0f, GameVersion.TSSM, Platform.GameCube);
        archive.AddNewAssetHost(wideParsHost, 0);
        archive.AddNewAssetHost(validParsHost, 0);
        archive.AddNewAssetHost(timerHost, 0);

        var undoBuffer = new UndoBuffer();
        using var historyManager = new AssetHistoryManager(archive, undoBuffer);

        // Convert TSSM -> BFBB/N100F; RefreshFromArchive must not throw on wide-flag ParticleSystem.
        var targetHeader = new ArchiveHeaderEditResult(
            Platform.GameCube,
            targetGame,
            DateTime.UnixEpoch,
            "CONVERTED");
        var prepared = ArchivePackConverter.PrepareEditPack(archive.Transformer.CaptureEditPackSnapshot(targetHeader));
        archive.Transformer.ApplyPreparedEditPack(prepared);

        historyManager.RefreshFromArchive();

        // AddAsset on wide-flag host (OverflowException) and untyped target host (NotSupportedException) must not throw.
        historyManager.AddAsset(wideParsHost);

        var dashTrack = new DashTrackAsset { Id = new EvilAssetId(0x76000013u), Name = "INCR_DTRK_HIST" };
        var dashTrackHost = AssetHost.FromEvilHop(dashTrack, targetGame, Platform.GameCube);
        historyManager.AddAsset(dashTrackHost);

        // Mutating a tracked valid ParticleSystem to wide flags and flushing must not throw or record a broken undo action.
        var validPars = Assert.IsType<ParticleSystemAsset>(validParsHost.EvilHopAsset);
        validPars.Flags = WideFlags;
        historyManager.FlushChangesToUndoBuffer(null, validParsHost, hard: true);
        Assert.False(undoBuffer.CanUndo);

        // Valid assets remain tracked and undoable.
        var timer = Assert.IsType<TimerAsset>(timerHost.EvilHopAsset);
        timer.Seconds = 25.0f;
        historyManager.FlushChangesToUndoBuffer(null, timerHost, hard: true);
        Assert.True(undoBuffer.CanUndo);

        undoBuffer.Undo();
        Assert.True(archive.TryGetHost(timerHost.AssetID, out var undoneTimerHost));
        Assert.Equal(10.0f, Assert.IsType<TimerAsset>(undoneTimerHost.EvilHopAsset).Seconds);
    }

    [Theory]
    [InlineData(GameVersion.BFBB)]
    [InlineData(GameVersion.N100F)]
    public void ArchiveSubscriber_SetupUndoBuffer_DoesNotThrowWhenAddingOrDeletingWideFlagParticleSystem(GameVersion targetGame)
    {
        using var archive = CreateHeadlessArchive(targetGame, Platform.GameCube);
        var undoBuffer = new UndoBuffer();
        var undoHost = new HeadlessUndoHost(undoBuffer);
        var editor = CreateStubEditorToken();
        archive.Subscriber.SetupUndoBuffer(editor, undoHost);

        var wideHost = CreateParticleSystemHost(0x76000020u, "PARS_WIDE_UNDO", WideFlags, targetGame, Platform.GameCube);

        using (new TransactionScope(() => undoBuffer.BeginTransaction(editor), () => undoBuffer.EndTransaction(editor)))
        {
            archive.AddNewAssetHost(wideHost, 0);
        }

        Assert.True(archive.ContainsAsset(wideHost.AssetID));

        using (new TransactionScope(() => undoBuffer.BeginTransaction(editor), () => undoBuffer.EndTransaction(editor)))
        {
            archive.RemoveAsset(wideHost.AssetID);
        }

        Assert.False(archive.ContainsAsset(wideHost.AssetID));

        // Adding a valid asset still records undo actions normally.
        var timerHost = CreateTimerHost(0x76000021u, "TIMER_UNDO", 7.0f, targetGame, Platform.GameCube);
        using (new TransactionScope(() => undoBuffer.BeginTransaction(editor), () => undoBuffer.EndTransaction(editor)))
        {
            archive.AddNewAssetHost(timerHost, 0);
        }

        Assert.True(archive.ContainsAsset(timerHost.AssetID));
        Assert.True(undoBuffer.CanUndo);
    }

    [Theory]
    [InlineData(GameVersion.BFBB)]
    [InlineData(GameVersion.N100F)]
    public void ArchiveHipImportService_ImportHip_WarnsSkipsExcludesLayerAndPreservesExisting_ForWideFlagParticleSystem(GameVersion targetGame)
    {
        var prompts = new HeadlessArchivePromptService(defaultConfirmResult: true);
        var archiveHost = new HeadlessArchiveHost(prompts: prompts);
        using var archive = CreateHeadlessArchive(targetGame, Platform.GameCube, host: archiveHost, autoLayers: false);

        // Pre-populate an existing valid asset with the same ID as the wide-flag incoming asset to verify overwrite preservation.
        const uint collidingId = 0x76000030u;
        var existingHost = CreateParticleSystemHost(collidingId, "PARS_EXISTING", ValidByteFlags, targetGame, Platform.GameCube);
        archive.AddNewAssetHost(existingHost, 0);

        var incomingWideRecord = CreateParticleSystemHost(collidingId, "PARS_INCOMING_WIDE", WideFlags, GameVersion.TSSM, Platform.GameCube)
            .ToAssetRecord(GameVersion.TSSM, Platform.GameCube);
        var incomingWideOnlyLayerRecord = CreateParticleSystemHost(0x76000031u, "PARS_INCOMING_WIDE_2", WideFlags, GameVersion.TSSM, Platform.GameCube)
            .ToAssetRecord(GameVersion.TSSM, Platform.GameCube);
        var incomingValidRecord = CreateParticleSystemHost(0x76000032u, "PARS_INCOMING_VALID", ValidByteFlags, GameVersion.TSSM, Platform.GameCube)
            .ToAssetRecord(GameVersion.TSSM, Platform.GameCube);

        var mixedLayer = new ArchiveLayerEntry
        {
            Type = LayerType.Default,
            AssetIds = [incomingWideRecord.AssetID, incomingValidRecord.AssetID],
            KeepsOpenedOrder = true
        };
        var wideOnlyLayer = new ArchiveLayerEntry
        {
            Type = LayerType.Default,
            AssetIds = [incomingWideOnlyLayerRecord.AssetID],
            KeepsOpenedOrder = true
        };

        var container = new ArchiveContainer(
            GameVersion.TSSM,
            Platform.GameCube,
            new ArchivePackageMetadata(),
            [incomingWideRecord, incomingWideOnlyLayerRecord, incomingValidRecord],
            [mixedLayer, wideOnlyLayer]);

        var importedIds = archive.Transformer.ImportHip(container, forceOverwrite: true).ToArray();

        // Only the valid asset was imported.
        Assert.Single(importedIds, incomingValidRecord.AssetID);
        Assert.True(archive.ContainsAsset(incomingValidRecord.AssetID));
        Assert.False(archive.ContainsAsset(incomingWideOnlyLayerRecord.AssetID));

        // Existing asset with colliding ID was preserved untouched even with forceOverwrite: true.
        Assert.True(archive.TryGetHost(collidingId, out var preservedHost));
        Assert.Equal("PARS_EXISTING", preservedHost.AssetName);
        Assert.Equal(ValidByteFlags, Assert.IsType<ParticleSystemAsset>(preservedHost.EvilHopAsset).Flags);

        // Excluded wide-flag IDs were removed from imported layers, and the wide-only layer was not added.
        Assert.Equal(2, archive.LayerCount); // initial layer + mixedLayer (now containing only incomingValidRecord)
        var importedLayerIds = archive.GetLayerAssetIDs(1);
        Assert.Single(importedLayerIds, incomingValidRecord.AssetID);
        Assert.DoesNotContain(incomingWideRecord.AssetID, importedLayerIds);
        Assert.DoesNotContain(incomingWideOnlyLayerRecord.AssetID, importedLayerIds);

        // Warnings were shown for both wide-flag assets.
        Assert.Equal(2, prompts.Diagnostics.Count);
        Assert.Contains(prompts.Diagnostics, d => d.Message.Contains("PARS_INCOMING_WIDE") && d.Message.Contains("0x00000101"));
        Assert.Contains(prompts.Diagnostics, d => d.Message.Contains("PARS_INCOMING_WIDE_2") && d.Message.Contains("0x00000101"));
    }

    [Fact]
    public void ArchiveHipImportService_ImportHip_AllowsWideFlagParticleSystem_WhenTargetIsTssm()
    {
        var prompts = new HeadlessArchivePromptService();
        var archiveHost = new HeadlessArchiveHost(prompts: prompts);
        using var archive = CreateHeadlessArchive(GameVersion.TSSM, Platform.GameCube, host: archiveHost, autoLayers: false);

        var incomingWideRecord = CreateParticleSystemHost(0x76000035u, "PARS_TSSM_WIDE", WideFlags, GameVersion.TSSM, Platform.GameCube)
            .ToAssetRecord(GameVersion.TSSM, Platform.GameCube);
        var layer = new ArchiveLayerEntry
        {
            Type = LayerType.Default,
            AssetIds = [incomingWideRecord.AssetID],
            KeepsOpenedOrder = true
        };
        var container = new ArchiveContainer(
            GameVersion.TSSM,
            Platform.GameCube,
            new ArchivePackageMetadata(),
            [incomingWideRecord],
            [layer]);

        var importedIds = archive.Transformer.ImportHip(container, forceOverwrite: false).ToArray();

        Assert.Single(importedIds, incomingWideRecord.AssetID);
        Assert.True(archive.TryGetHost(incomingWideRecord.AssetID, out var importedHost));
        Assert.Equal(WideFlags, Assert.IsType<ParticleSystemAsset>(importedHost.EvilHopAsset).Flags);
        Assert.Empty(prompts.Diagnostics);
    }

    [Theory]
    [InlineData(GameVersion.BFBB)]
    [InlineData(GameVersion.N100F)]
    public void Archive_AddMultipleAssetHosts_WarnsSkipsAndPreservesExistingOnOverwrite_ForWideFlagParticleSystem(GameVersion targetGame)
    {
        var prompts = new HeadlessArchivePromptService();
        var archiveHost = new HeadlessArchiveHost(prompts: prompts);
        using var archive = CreateHeadlessArchive(targetGame, Platform.GameCube, host: archiveHost, autoLayers: false);
        archive.AddLayer(LayerType.Default); // layer 1

        // Existing asset in layer 0; pasting into layer 1 with overwrite=true would normally call RemoveAsset(id).
        const uint crossLayerId = 0x76000040u;
        var existingCrossLayer = CreateParticleSystemHost(crossLayerId, "EXISTING_CROSS_LAYER", ValidByteFlags, targetGame, Platform.GameCube);
        archive.AddNewAssetHost(existingCrossLayer, 0);

        // Existing asset in layer 1; pasting into layer 1 with overwrite=true would normally replaceInPlace.
        const uint sameLayerId = 0x76000041u;
        var existingSameLayer = CreateParticleSystemHost(sameLayerId, "EXISTING_SAME_LAYER", ValidByteFlags, targetGame, Platform.GameCube);
        archive.AddNewAssetHost(existingSameLayer, 1);

        var wideCrossLayer = CreateParticleSystemHost(crossLayerId, "PASTE_WIDE_CROSS", WideFlags, GameVersion.TSSM, Platform.GameCube);
        var wideSameLayer = CreateParticleSystemHost(sameLayerId, "PASTE_WIDE_SAME", WideFlags, GameVersion.TSSM, Platform.GameCube);
        var validHost = CreateParticleSystemHost(0x76000042u, "PASTE_VALID", ValidByteFlags, GameVersion.TSSM, Platform.GameCube);

        var added = archive.AddMultipleAssetHosts([wideCrossLayer, wideSameLayer, validHost], layerIndex: 1, overwrite: true);

        // Only the valid host was added.
        AssetHost addedHost = Assert.Single(added);
        Assert.Equal(validHost.AssetID, addedHost.AssetID);
        Assert.Equal(targetGame, addedHost.Game);

        // Both existing assets were preserved untouched in their original layers.
        Assert.True(archive.TryGetHost(crossLayerId, out var preservedCross));
        Assert.Equal("EXISTING_CROSS_LAYER", preservedCross.AssetName);
        Assert.Equal(0, archive.GetLayerFromAssetID(crossLayerId));

        Assert.True(archive.TryGetHost(sameLayerId, out var preservedSame));
        Assert.Equal("EXISTING_SAME_LAYER", preservedSame.AssetName);
        Assert.Equal(1, archive.GetLayerFromAssetID(sameLayerId));

        // Warnings were shown for both wide-flag hosts.
        Assert.Equal(2, prompts.Diagnostics.Count);
        Assert.Contains(prompts.Diagnostics, d => d.Message.Contains("PASTE_WIDE_CROSS") && d.Message.Contains("0x00000101"));
        Assert.Contains(prompts.Diagnostics, d => d.Message.Contains("PASTE_WIDE_SAME") && d.Message.Contains("0x00000101"));

        // With overwrite: false, wide-flag host is also skipped without mutating its name/ID.
        prompts.ClearDiagnostics();
        var wideNoOverwrite = CreateParticleSystemHost(crossLayerId, "PASTE_WIDE_NO_OVERWRITE", WideFlags, GameVersion.TSSM, Platform.GameCube);
        var addedNoOverwrite = archive.AddMultipleAssetHosts([wideNoOverwrite], layerIndex: 1, overwrite: false);

        Assert.Empty(addedNoOverwrite);
        Assert.Equal(crossLayerId, wideNoOverwrite.AssetID);
        Assert.Equal("PASTE_WIDE_NO_OVERWRITE", wideNoOverwrite.AssetName);
        Assert.Single(prompts.Diagnostics);
    }

    [Fact]
    public void Archive_AddMultipleAssetHosts_AllowsWideFlagParticleSystem_WhenTargetIsTssm()
    {
        var prompts = new HeadlessArchivePromptService();
        var archiveHost = new HeadlessArchiveHost(prompts: prompts);
        using var archive = CreateHeadlessArchive(GameVersion.TSSM, Platform.GameCube, host: archiveHost, autoLayers: false);

        var wideHost = CreateParticleSystemHost(0x76000045u, "PASTE_TSSM_WIDE", WideFlags, GameVersion.TSSM, Platform.GameCube);
        var added = archive.AddMultipleAssetHosts([wideHost], layerIndex: 0, overwrite: false);

        Assert.Single(added, wideHost);
        Assert.True(archive.TryGetHost(wideHost.AssetID, out var stored));
        Assert.Equal(WideFlags, Assert.IsType<ParticleSystemAsset>(stored.EvilHopAsset).Flags);
        Assert.Empty(prompts.Diagnostics);
    }
}
