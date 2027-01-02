using EvilHop.Assets;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Other.Async;
using IndustrialPark.Undo;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Xunit;
using IndustrialPark.Undo.Actions;
using IndustrialPark.ArchiveEditors.Other;
using EvilAssetId = EvilHop.Common.AssetId;

namespace IndustrialParkTest.Undo;

public sealed class ConvertArchiveUndoAndTargetSupportTests
{
    private static Archive CreateHeadlessArchive(GameVersion game, Platform platform)
    {
        var archive = new Archive(
            platform,
            game,
            new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            "2026-01-01",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: HeadlessArchiveHost.Instance);
        archive.AddLayer(LayerType.Default);
        return archive;
    }

    private static ArchiveEditor CreateStubEditorToken() =>
        (ArchiveEditor)RuntimeHelpers.GetUninitializedObject(typeof(ArchiveEditor));

    private static AssetHost AddTimerHost(Archive archive, uint assetId, string name, float seconds)
    {
        var timer = new TimerAsset
        {
            Id = new EvilAssetId(assetId),
            Name = name,
            Seconds = seconds
        };
        var host = AssetHost.FromEvilHop(timer, archive.Game, archive.Platform);
        archive.AddNewAssetHost(host, 0);
        return host;
    }

    [Fact]
    public void ConvertArchive_BfbbGameCubeToXbox_RefreshesHistoryManagerAndUndoesTimerEditCleanly()
    {
        var archive = CreateHeadlessArchive(GameVersion.BFBB, Platform.GameCube);
        try
        {
            var timerHost = AddTimerHost(archive, 0x71000001u, "TEST_TIMER", 12.5f);
            var undoBuffer = new UndoBuffer();
            using var historyManager = new AssetHistoryManager(archive, undoBuffer);
            historyManager.AddAsset(timerHost);

            var targetHeader = new ArchiveHeaderEditResult(
                Platform.Xbox,
                GameVersion.BFBB,
                new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc),
                "2026-01-02");

            var snapshot = archive.Transformer.CaptureEditPackSnapshot(targetHeader);
            var prepared = ArchivePackConverter.PrepareEditPack(snapshot);
            archive.Transformer.ApplyPreparedEditPack(prepared);

            // Refresh history after ApplyPreparedEditPack retargets all hosts.
            historyManager.RefreshFromArchive();

            Assert.Equal(Platform.Xbox, archive.Platform);
            Assert.Equal(GameVersion.BFBB, archive.Game);
            Assert.Equal(Platform.Xbox, timerHost.Platform);

            var timer = Assert.IsType<TimerAsset>(timerHost.EvilHopAsset);
            timer.Seconds = 42.0f;

            historyManager.FlushChangesToUndoBuffer(null, timerHost, hard: true);
            Assert.True(undoBuffer.CanUndo);

            undoBuffer.Undo();

            Assert.True(archive.TryGetHost(timerHost.AssetID, out var undoneHost));
            Assert.Equal(SupportState.Typed, undoneHost.SupportState);
            var undoneTimer = Assert.IsType<TimerAsset>(undoneHost.EvilHopAsset);
            Assert.Equal(12.5f, undoneTimer.Seconds);

            undoBuffer.Redo();

            Assert.True(archive.TryGetHost(timerHost.AssetID, out var redoneHost));
            Assert.Equal(SupportState.Typed, redoneHost.SupportState);
            var redoneTimer = Assert.IsType<TimerAsset>(redoneHost.EvilHopAsset);
            Assert.Equal(42.0f, redoneTimer.Seconds);
        }
        finally
        {
            archive.Dispose();
        }
    }

    private sealed class HeadlessUndoHost(UndoBuffer undoBuffer) : IUndoTransactionHost
    {
        public object GetTransactionOwner(IndustrialPark.Assets.Asset asset) => null;
        public object GetTransactionOwner(AssetHost host) => null;
        public void BeginTransaction(object owner) => undoBuffer.BeginTransaction(owner as ArchiveEditor);
        public void EndTransaction(object owner) => undoBuffer.EndTransaction(owner as ArchiveEditor);
        public void AddActionToTransaction(object owner, IReversibleAction action) => undoBuffer.AddActionToTransaction(owner as ArchiveEditor, action);
    }

    [Fact]
    public async Task ConvertArchive_RemovesPreConversionUndoEntriesForConvertedArchiveOnly_WithoutOpenOrEmptyTransactions()
    {
        var convertedArchive = CreateHeadlessArchive(GameVersion.BFBB, Platform.GameCube);
        var otherArchive = CreateHeadlessArchive(GameVersion.BFBB, Platform.GameCube);
        var diagnostics = new List<string>();
        var undoBuffer = new UndoBuffer(
            UndoBuffer.DefaultMaxActionCount,
            UndoBuffer.DefaultMaxSerializedBytes,
            diagnosticCallback: diagnostics.Add,
            isTargetBusyOrClosing: _ => false);
        var undoHost = new HeadlessUndoHost(undoBuffer);

        var convertedEditor = CreateStubEditorToken();
        var otherEditor = CreateStubEditorToken();

        convertedArchive.Subscriber.SetupUndoBuffer(convertedEditor, undoHost);
        otherArchive.Subscriber.SetupUndoBuffer(otherEditor, undoHost);

        var runner = new AsyncOperationRunner();
        var asyncHost = new AsyncProgressOperationHost(
            setUiEnabled: _ => { },
            createProgressBar: (_, _) => null,
            sharedRunner: runner,
            isExternalBusy: () => false);

        try
        {
            using var historyManager = new AssetHistoryManager(convertedArchive, undoBuffer);

            // Record pre-conversion AssetAddedAction for convertedEditor.
            AssetHost convertedTimer;
            using (new TransactionScope(() => undoBuffer.BeginTransaction(convertedEditor), () => undoBuffer.EndTransaction(convertedEditor)))
            {
                convertedTimer = AddTimerHost(convertedArchive, 0x72000001u, "CONVERTED_TIMER", 12.5f);
            }
            historyManager.AddAsset(convertedTimer);

            // Record pre-conversion AssetDataSwappedAction for convertedEditor.
            var convertedInitialBytes = convertedTimer.ToAssetRecord(convertedArchive.Game, convertedArchive.Platform).Data;
            var convertedSwapNext = new TimerAsset { Id = new EvilAssetId(convertedTimer.AssetID), Name = convertedTimer.AssetName, Seconds = 20.0f };
            var convertedSwapNextBytes = AssetHost.FromEvilHop(convertedSwapNext, convertedArchive.Game, convertedArchive.Platform)
                .ToAssetRecord(convertedArchive.Game, convertedArchive.Platform).Data;
            undoBuffer.AddAction(new MultiAction(convertedEditor,
            [
                new AssetDataSwappedAction(
                    convertedArchive,
                    convertedTimer.AssetID,
                    convertedInitialBytes,
                    convertedSwapNextBytes,
                    convertedArchive.Game,
                    convertedArchive.Platform)
            ]));

            // Record AssetAddedAction and AssetDataSwappedAction for otherEditor.
            AssetHost otherTimer;
            using (new TransactionScope(() => undoBuffer.BeginTransaction(otherEditor), () => undoBuffer.EndTransaction(otherEditor)))
            {
                otherTimer = AddTimerHost(otherArchive, 0x72000002u, "OTHER_TIMER", 5.0f);
            }
            var otherInitialBytes = otherTimer.ToAssetRecord(otherArchive.Game, otherArchive.Platform).Data;
            var otherEditedTimer = new TimerAsset { Id = new EvilAssetId(otherTimer.AssetID), Name = otherTimer.AssetName, Seconds = 9.0f };
            var otherEditedBytes = AssetHost.FromEvilHop(otherEditedTimer, otherArchive.Game, otherArchive.Platform)
                .ToAssetRecord(otherArchive.Game, otherArchive.Platform).Data;
            undoBuffer.AddAction(new MultiAction(otherEditor,
            [
                new AssetDataSwappedAction(
                    otherArchive,
                    otherTimer.AssetID,
                    otherInitialBytes,
                    otherEditedBytes,
                    otherArchive.Game,
                    otherArchive.Platform)
            ]));

            Assert.Equal(4, undoBuffer.ActionCount);

            var coordinator = new ArchiveEditorBulkTransformCoordinator(
                asyncOperationHost: asyncHost,
                isIoRunning: () => false,
                isDisposed: () => false,
                isDisposing: () => false,
                isClosing: () => false,
                getCurrentArchive: () => convertedArchive,
                beginTransactionScope: () => new TransactionScope(
                    () => undoBuffer.BeginTransaction(convertedEditor),
                    () => undoBuffer.EndTransaction(convertedEditor)));

            var outcome = await coordinator.ConvertArchiveAsync(
                promptArchiveHeader: _ => new ArchiveHeaderEditResult(
                    Platform.Xbox,
                    GameVersion.BFBB,
                    new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc),
                    "2026-01-02"),
                captureSnapshot: (arch, header) => arch.Transformer.CaptureEditPackSnapshot(header),
                prepareConversion: ArchiveTransformer.PrepareEditPack,
                applyPreparedConversion: (arch, prepared) => arch.Transformer.ApplyPreparedEditPack(prepared),
                onConverted: (_, _) =>
                {
                    undoBuffer.RemoveActionsOfArchive(convertedEditor);
                    historyManager.RefreshFromArchive();
                });

            Assert.True(outcome.Succeeded);
            Assert.True(outcome.Result);
            Assert.Empty(diagnostics);

            // Only the 2 entries belonging to otherEditor remain; convertedEditor's 2 entries were removed
            // and no empty conversion transaction was added.
            Assert.Equal(2, undoBuffer.ActionCount);
            Assert.True(undoBuffer.CanUndo);
            string bufferSummary = undoBuffer.ToString();
            Assert.DoesNotContain("CONVERTED_TIMER", bufferSummary);
            Assert.Contains("OTHER_TIMER", bufferSummary);

            // Starting and ending a fresh transaction on convertedEditor succeeds with no stray open transaction.
            undoBuffer.BeginTransaction(convertedEditor);
            undoBuffer.EndTransaction(convertedEditor);
            Assert.Empty(diagnostics);
            Assert.Equal(2, undoBuffer.ActionCount);
        }
        finally
        {
            asyncHost.Dispose();
            runner.Dispose();
            convertedArchive.Dispose();
            otherArchive.Dispose();
        }
    }

    [Fact]
    public void GetUnconvertableAssetHosts_And_PrepareEditPack_ReportTargetUntypedDashTrack_IncrediblesToBfbb()
    {
        var archive = CreateHeadlessArchive(GameVersion.Incredibles, Platform.GameCube);
        try
        {
            var dashTrack = new DashTrackAsset
            {
                Id = new EvilAssetId(0x73000001u),
                Name = "INCR_DTRK"
            };
            var dashTrackHost = AssetHost.FromEvilHop(dashTrack, GameVersion.Incredibles, Platform.GameCube);
            archive.AddNewAssetHost(dashTrackHost, 0);

            var timerHost = AddTimerHost(archive, 0x73000002u, "SHARED_TIMER", 3.5f);

            Assert.Equal(SupportState.Typed, dashTrackHost.SupportState);
            Assert.Equal(SupportState.Typed, timerHost.SupportState);

            // Without targetGame, source-typed DashTrack is not reported.
            Assert.Empty(AssetService.GetUnconvertableAssetHosts(archive.Hosts));

            // With targetGame = BFBB, DashTrack is reported while Timer is omitted.
            var directReport = AssetService.GetUnconvertableAssetHosts(archive.Hosts, GameVersion.BFBB).ToArray();
            Assert.Single(directReport);
            Assert.Contains("INCR_DTRK", directReport[0]);
            Assert.DoesNotContain(directReport, entry => entry.Contains("SHARED_TIMER"));

            // ArchivePackConverter.PrepareEditPack passes snapshot.Header.Game and produces the same report.
            var targetHeader = new ArchiveHeaderEditResult(
                Platform.GameCube,
                GameVersion.BFBB,
                DateTime.UnixEpoch,
                "CONVERTED");
            var snapshot = archive.Transformer.CaptureEditPackSnapshot(targetHeader);
            var prepared = ArchivePackConverter.PrepareEditPack(snapshot);

            Assert.Single(prepared.Unconvertable);
            Assert.Contains("INCR_DTRK", prepared.Unconvertable[0]);
            Assert.DoesNotContain(prepared.Unconvertable, entry => entry.Contains("SHARED_TIMER"));

            // RefreshFromArchive after applying conversion does not throw even when an unconvertable host is present.
            archive.Transformer.ApplyPreparedEditPack(prepared);
            using var historyManager = new AssetHistoryManager(archive, new UndoBuffer());
            historyManager.RefreshFromArchive();
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void GetUnconvertableAssetHosts_And_PrepareEditPack_ReportTargetUntypedBungeeHookV13_BfbbToN100F()
    {
        var archive = CreateHeadlessArchive(GameVersion.BFBB, Platform.GameCube);
        try
        {
            var bungeeHook = new BungeeHookDynamicAsset
            {
                Id = new EvilAssetId(0x74000001u),
                Name = "BFBB_BUNGEE_V13"
            };
            bungeeHook.Physical.Version = 13;
            var bungeeHost = AssetHost.FromEvilHop(bungeeHook, GameVersion.BFBB, Platform.GameCube);
            archive.AddNewAssetHost(bungeeHost, 0);

            var timerHost = AddTimerHost(archive, 0x74000002u, "SHARED_TIMER", 5.0f);

            Assert.Equal(SupportState.Typed, bungeeHost.SupportState);
            Assert.Equal(SupportState.Typed, timerHost.SupportState);

            var directReport = AssetService.GetUnconvertableAssetHosts(archive.Hosts, GameVersion.N100F).ToArray();
            Assert.Single(directReport);
            Assert.Contains("BFBB_BUNGEE_V13", directReport[0]);
            Assert.DoesNotContain(directReport, entry => entry.Contains("SHARED_TIMER"));

            var targetHeader = new ArchiveHeaderEditResult(
                Platform.GameCube,
                GameVersion.N100F,
                DateTime.UnixEpoch,
                "CONVERTED");
            var snapshot = archive.Transformer.CaptureEditPackSnapshot(targetHeader);
            var prepared = ArchivePackConverter.PrepareEditPack(snapshot);

            Assert.Single(prepared.Unconvertable);
            Assert.Contains("BFBB_BUNGEE_V13", prepared.Unconvertable[0]);
            Assert.DoesNotContain(prepared.Unconvertable, entry => entry.Contains("SHARED_TIMER"));
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void GetUnconvertableAssetHosts_And_PrepareEditPack_ReportTargetUntypedRingV2_TssmToBfbb_AndPreservePayloadReporting()
    {
        var archive = CreateHeadlessArchive(GameVersion.TSSM, Platform.GameCube);
        try
        {
            var ring = new RingDynamicAsset
            {
                Id = new EvilAssetId(0x75000001u),
                Name = "TSSM_RING_V2"
            };
            ring.Physical.Version = 2;
            var ringHost = AssetHost.FromEvilHop(ring, GameVersion.TSSM, Platform.GameCube);
            archive.AddNewAssetHost(ringHost, 0);

            var sndi = new SoundInfoAsset
            {
                Id = new EvilAssetId(0x75000002u),
                Name = "TSSM_SNDI"
            };
            var sndiHost = AssetHost.FromEvilHop(sndi, GameVersion.TSSM, Platform.GameCube);
            archive.AddNewAssetHost(sndiHost, 0);

            var timerHost = AddTimerHost(archive, 0x75000003u, "SHARED_TIMER", 8.0f);

            Assert.Equal(SupportState.Typed, ringHost.SupportState);
            Assert.Equal(SupportState.Typed, timerHost.SupportState);

            var directReport = AssetService.GetUnconvertableAssetHosts(archive.Hosts, GameVersion.BFBB).ToArray();
            Assert.Equal(2, directReport.Length);
            Assert.Contains(directReport, entry => entry.Contains("TSSM_RING_V2"));
            Assert.Contains(directReport, entry => entry.Contains("TSSM_SNDI"));
            Assert.DoesNotContain(directReport, entry => entry.Contains("SHARED_TIMER"));

            var targetHeader = new ArchiveHeaderEditResult(
                Platform.GameCube,
                GameVersion.BFBB,
                DateTime.UnixEpoch,
                "CONVERTED");
            var snapshot = archive.Transformer.CaptureEditPackSnapshot(targetHeader);
            var prepared = ArchivePackConverter.PrepareEditPack(snapshot);

            Assert.Equal(2, prepared.Unconvertable.Count);
            Assert.Contains(prepared.Unconvertable, entry => entry.Contains("TSSM_RING_V2"));
            Assert.Contains(prepared.Unconvertable, entry => entry.Contains("TSSM_SNDI"));
            Assert.DoesNotContain(prepared.Unconvertable, entry => entry.Contains("SHARED_TIMER"));
        }
        finally
        {
            archive.Dispose();
        }
    }
}
