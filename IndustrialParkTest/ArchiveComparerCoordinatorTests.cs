using EvilHop.Assets;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xunit;

namespace IndustrialParkTest;

public class ArchiveComparerCoordinatorTests
{
    [Fact]
    public void ComputeSelectionDefaults_HandlesZeroOneAndMultipleArchives()
    {
        Assert.Equal(new ArchiveComparerSelectionDefaults(-1, -1, false),
            ArchiveComparerCoordinator.ComputeSelectionDefaults(0));

        Assert.Equal(new ArchiveComparerSelectionDefaults(0, 0, false),
            ArchiveComparerCoordinator.ComputeSelectionDefaults(1));

        Assert.Equal(new ArchiveComparerSelectionDefaults(0, 1, true),
            ArchiveComparerCoordinator.ComputeSelectionDefaults(2));

        Assert.Equal(new ArchiveComparerSelectionDefaults(0, 1, true),
            ArchiveComparerCoordinator.ComputeSelectionDefaults(5));
    }

    [Fact]
    public void ValidateSelection_RejectsNullOrSameArchiveAndAcceptsDistinctArchives()
    {
        var first = new object();
        var second = new object();

        var missingSource = ArchiveComparerCoordinator.ValidateSelection(null, second);
        Assert.False(missingSource.IsValid);
        Assert.Contains("Select both", missingSource.WarningMessage);

        var missingDest = ArchiveComparerCoordinator.ValidateSelection(first, null);
        Assert.False(missingDest.IsValid);

        var same = ArchiveComparerCoordinator.ValidateSelection(first, first);
        Assert.False(same.IsValid);
        Assert.Contains("must be different", same.WarningMessage);

        var valid = ArchiveComparerCoordinator.ValidateSelection(first, second);
        Assert.True(valid.IsValid);
        Assert.Null(valid.WarningMessage);
    }

    [Fact]
    public void IsEditorSelectable_RequiresOpenNonBusyNonDisposedEditorWithArchive()
    {
        var archive = new object();

        Assert.True(ArchiveComparerCoordinator.IsEditorSelectable(
            new ArchiveComparerEditorState(archive, IsBusyOrClosing: false, IsDisposed: false)));
        Assert.False(ArchiveComparerCoordinator.IsEditorSelectable(
            new ArchiveComparerEditorState(null, IsBusyOrClosing: false, IsDisposed: false)));
        Assert.False(ArchiveComparerCoordinator.IsEditorSelectable(
            new ArchiveComparerEditorState(archive, IsBusyOrClosing: true, IsDisposed: false)));
        Assert.False(ArchiveComparerCoordinator.IsEditorSelectable(
            new ArchiveComparerEditorState(archive, IsBusyOrClosing: false, IsDisposed: true)));
        Assert.False(ArchiveComparerCoordinator.IsEditorSelectable(
            new ArchiveComparerEditorState(archive, IsBusyOrClosing: true, IsDisposed: true)));
    }

    [Fact]
    public void ValidateSelection_EditorStateOverload_RejectsDisposedBusyNullAndDuplicateArchives()
    {
        var first = new object();
        var second = new object();
        var validFirst = new ArchiveComparerEditorState(first);
        var validSecond = new ArchiveComparerEditorState(second);

        var valid = ArchiveComparerCoordinator.ValidateSelection(validFirst, validSecond);
        Assert.True(valid.IsValid);
        Assert.Null(valid.WarningMessage);

        var disposedSource = ArchiveComparerCoordinator.ValidateSelection(
            new ArchiveComparerEditorState(first, IsDisposed: true), validSecond);
        Assert.False(disposedSource.IsValid);
        Assert.Contains("closed", disposedSource.WarningMessage, StringComparison.OrdinalIgnoreCase);

        var disposedDest = ArchiveComparerCoordinator.ValidateSelection(
            validFirst, new ArchiveComparerEditorState(second, IsDisposed: true));
        Assert.False(disposedDest.IsValid);
        Assert.Contains("closed", disposedDest.WarningMessage, StringComparison.OrdinalIgnoreCase);

        var busySource = ArchiveComparerCoordinator.ValidateSelection(
            new ArchiveComparerEditorState(first, IsBusyOrClosing: true), validSecond);
        Assert.False(busySource.IsValid);
        Assert.Contains("busy or closing", busySource.WarningMessage, StringComparison.OrdinalIgnoreCase);

        var busyDest = ArchiveComparerCoordinator.ValidateSelection(
            validFirst, new ArchiveComparerEditorState(second, IsBusyOrClosing: true));
        Assert.False(busyDest.IsValid);
        Assert.Contains("busy or closing", busyDest.WarningMessage, StringComparison.OrdinalIgnoreCase);

        var nullArchive = ArchiveComparerCoordinator.ValidateSelection(
            new ArchiveComparerEditorState(null), validSecond);
        Assert.False(nullArchive.IsValid);
        Assert.Contains("Select both", nullArchive.WarningMessage);

        var duplicate = ArchiveComparerCoordinator.ValidateSelection(validFirst, validFirst);
        Assert.False(duplicate.IsValid);
        Assert.Contains("must be different", duplicate.WarningMessage);
    }

    [Fact]
    public void RevalidateSelectionAfterDialog_AcceptsUnchangedOpenIdleArchivesAndRejectsStateChanges()
    {
        var source = new object();
        var destination = new object();
        var replacement = new object();
        var openSource = new ArchiveComparerEditorState(source);
        var openDestination = new ArchiveComparerEditorState(destination);

        var valid = ArchiveComparerCoordinator.RevalidateSelectionAfterDialog(
            isOperationRunning: false, source, openSource, destination, openDestination);
        Assert.True(valid.IsValid);
        Assert.Null(valid.WarningMessage);

        var running = ArchiveComparerCoordinator.RevalidateSelectionAfterDialog(
            isOperationRunning: true, source, openSource, destination, openDestination);
        Assert.False(running.IsValid);
        Assert.Contains("already in progress", running.WarningMessage, StringComparison.OrdinalIgnoreCase);

        var disposedSource = ArchiveComparerCoordinator.RevalidateSelectionAfterDialog(
            false, source, new ArchiveComparerEditorState(source, IsDisposed: true), destination, openDestination);
        Assert.False(disposedSource.IsValid);
        Assert.Contains("closed", disposedSource.WarningMessage, StringComparison.OrdinalIgnoreCase);

        var busyDestination = ArchiveComparerCoordinator.RevalidateSelectionAfterDialog(
            false, source, openSource, destination, new ArchiveComparerEditorState(destination, IsBusyOrClosing: true));
        Assert.False(busyDestination.IsValid);
        Assert.Contains("busy", busyDestination.WarningMessage, StringComparison.OrdinalIgnoreCase);

        var closedSourceArchive = ArchiveComparerCoordinator.RevalidateSelectionAfterDialog(
            false, source, new ArchiveComparerEditorState(null), destination, openDestination);
        Assert.False(closedSourceArchive.IsValid);
        Assert.Contains("no longer open", closedSourceArchive.WarningMessage, StringComparison.OrdinalIgnoreCase);

        var replacedSource = ArchiveComparerCoordinator.RevalidateSelectionAfterDialog(
            false, source, new ArchiveComparerEditorState(replacement), destination, openDestination);
        Assert.False(replacedSource.IsValid);
        Assert.Contains("changed", replacedSource.WarningMessage, StringComparison.OrdinalIgnoreCase);

        var replacedDestination = ArchiveComparerCoordinator.RevalidateSelectionAfterDialog(
            false, source, openSource, destination, new ArchiveComparerEditorState(replacement));
        Assert.False(replacedDestination.IsValid);
        Assert.Contains("changed", replacedDestination.WarningMessage, StringComparison.OrdinalIgnoreCase);

        var duplicate = ArchiveComparerCoordinator.RevalidateSelectionAfterDialog(
            false, source, openSource, source, openSource);
        Assert.False(duplicate.IsValid);
        Assert.Contains("must be different", duplicate.WarningMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RevalidateSelectionAfterDialog_RejectsWhenProgressCoordinatorIsRunning()
    {
        var ct = TestContext.Current.CancellationToken;
        using var runner = new AsyncOperationRunner();
        using var coordinator = new AsyncProgressCoordinator(sharedRunner: runner);
        var source = new object();
        var destination = new object();

        var operationStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseOperation = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runningTask = coordinator.RunAsync(
            "Comparing Archives",
            async (_, token) =>
            {
                operationStarted.TrySetResult();
                await releaseOperation.Task.WaitAsync(token).ConfigureAwait(false);
            },
            cancellationToken: ct);

        try
        {
            await operationStarted.Task.WaitAsync(TimeSpan.FromSeconds(30), ct);
            var result = ArchiveComparerCoordinator.RevalidateSelectionAfterDialog(
                coordinator.IsRunning,
                source,
                new ArchiveComparerEditorState(source),
                destination,
                new ArchiveComparerEditorState(destination));
            Assert.False(result.IsValid);
            Assert.Contains("already in progress", result.WarningMessage, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            releaseOperation.TrySetResult();
            await runningTask;
        }
    }

    [Theory]
    [InlineData("C:\\levels\\hb01.hip", "hb01", "hip", "hb01_delta")]
    [InlineData("C:\\levels\\hb01.hop", "hb01", "hop", "hb01_delta")]
    [InlineData("", "", "", "archive_delta")]
    [InlineData(null, null, "", "archive_delta")]
    public void BuildDeltaSaveDefaults_ComputesExtensionAndDefaultFileName(
        string currentFilePath,
        string levelName,
        string expectedExt,
        string expectedFileName)
    {
        var defaults = ArchiveComparerCoordinator.BuildDeltaSaveDefaults(currentFilePath, levelName);
        Assert.Equal(expectedExt, defaults.DefaultExtension);
        Assert.Equal(expectedFileName, defaults.FileName);
    }

    [Fact]
    public void FormatArchiveLabel_FormatsLevelAndPath()
    {
        Assert.Equal("[hb01] C:\\hb01.hip", ArchiveComparerCoordinator.FormatArchiveLabel("hb01", "C:\\hb01.hip"));
        Assert.Equal("[hb01] ", ArchiveComparerCoordinator.FormatArchiveLabel("hb01", null));
    }

    [Fact]
    public void FormatArchiveLabel_ArchiveOverload_HandlesNullAndNonNullArchive()
    {
        Assert.Equal(ArchiveComparerCoordinator.ClosedArchiveLabel, ArchiveComparerCoordinator.FormatArchiveLabel((Archive)null));

        var archive = new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.UnixEpoch, "", autoLayers: false, addDefaultAssets: false, subscriptions: false);
        Assert.Equal(
            ArchiveComparerCoordinator.FormatArchiveLabel(archive.LevelName, archive.CurrentFilePath),
            ArchiveComparerCoordinator.FormatArchiveLabel(archive));
    }

    [Fact]
    public void BuildReport_FormatsAllFourComparisonSections()
    {
        var sourceOnly = new AssetGeneric("SRC_ONLY", AssetType.Texture, [1, 2]) { assetID = 0x11111111 };
        var destOnly = new AssetGeneric("DST_ONLY", AssetType.Model, [3, 4]) { assetID = 0x22222222 };
        var modSrc = new AssetGeneric("MOD_ASSET", AssetType.SimpleObject, [5]) { assetID = 0x33333333 };
        var modDst = new AssetGeneric("MOD_ASSET", AssetType.SimpleObject, [6]) { assetID = 0x33333333 };
        var sameSrc = new AssetGeneric("SAME_ASSET", AssetType.Trigger, [7]) { assetID = 0x44444444 };
        var sameDst = new AssetGeneric("SAME_ASSET", AssetType.Trigger, [7]) { assetID = 0x44444444 };

        var comparison = new ArchiveComparisonResult(
            [new ArchiveAssetComparison(sourceOnly, null, [1, 2], null)],
            [new ArchiveAssetComparison(null, destOnly, null, [3, 4])],
            [new ArchiveAssetComparison(modSrc, modDst, [5], [6])],
            [new ArchiveAssetComparison(sameSrc, sameDst, [7], [7])]);

        string report = ArchiveComparerCoordinator.BuildReport(comparison);

        Assert.Contains("Assets present in source but not destination (1)", report);
        Assert.Contains("11111111 [Texture] SRC_ONLY", report);
        Assert.Contains("Assets present in destination but not source (1)", report);
        Assert.Contains("22222222 [Model] DST_ONLY", report);
        Assert.Contains("Assets present in both with modified data (1)", report);
        Assert.Contains("33333333 [SimpleObject] MOD_ASSET", report);
        Assert.Contains("Assets present in both with identical data (1)", report);
        Assert.Contains("44444444 [Trigger] SAME_ASSET", report);
    }

    [Fact]
    public void BuildReport_ThrowsOnNullComparison()
    {
        Assert.Throws<ArgumentNullException>((Action)(() => ArchiveComparerCoordinator.BuildReport(null)));
    }

    [Fact]
    public void FormatAsset_AssetHost_FormatsEvilHopAndLegacyHosts()
    {
        var evilHopAsset = new CameraCurveAsset
        {
            Id = new AssetId(0x0A1B2C3Du),
            Name = "EVIL_CCRV"
        };
        var evilHopHost = AssetHost.FromEvilHop(evilHopAsset, GameVersion.BFBB, Platform.GameCube);
        Assert.True(evilHopHost.IsEvilHopBacked);
        Assert.Null(evilHopHost.LegacyAsset);

        Assert.Equal("0A1B2C3D [CameraCurve] EVIL_CCRV", ArchiveComparerCoordinator.FormatAsset(evilHopHost));

        var legacyAsset = new AssetGeneric("LEGACY_TEX", AssetType.Texture, [1, 2]) { assetID = 0x1234ABCD };
        var legacyHost = AssetHost.FromLegacy(legacyAsset, Platform.GameCube);
        Assert.Equal("1234ABCD [Texture] LEGACY_TEX", ArchiveComparerCoordinator.FormatAsset(legacyHost));
    }

    [Fact]
    public void FormatAsset_AssetHost_ThrowsOnNullHost()
    {
        Assert.Throws<ArgumentNullException>((Action)(() => ArchiveComparerCoordinator.FormatAsset((AssetHost)null)));
    }

    [Fact]
    public void BuildReport_FormatsEvilHopAndMixedCompareArchivesResultsAcrossAllFourSections()
    {
        var source = new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.UnixEpoch, "", autoLayers: false, addDefaultAssets: false, subscriptions: false);
        var destination = new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.UnixEpoch, "", autoLayers: false, addDefaultAssets: false, subscriptions: false);
        int srcLayer = source.AddLayer();
        int dstLayer = destination.AddLayer();

        var evilSrcOnly = new CameraCurveAsset { Id = new AssetId(0x01000001u), Name = "EVIL_SRC_ONLY" };
        var evilDstOnly = new CameraCurveAsset { Id = new AssetId(0x01000002u), Name = "EVIL_DST_ONLY" };
        var evilModSrc = new CameraCurveAsset { Id = new AssetId(0x01000003u), Name = "EVIL_MOD", TransitionTime = 1.0f };
        var evilModDst = new CameraCurveAsset { Id = new AssetId(0x01000003u), Name = "EVIL_MOD", TransitionTime = 2.5f };
        var evilSameSrc = new CameraCurveAsset { Id = new AssetId(0x01000004u), Name = "EVIL_SAME", TransitionTime = 3.0f };
        var evilSameDst = new CameraCurveAsset { Id = new AssetId(0x01000004u), Name = "EVIL_SAME", TransitionTime = 3.0f };

        var legacySrcOnly = new AssetSIMP("LEGACY_SRC_ONLY", SharpDX.Vector3.Zero, AssetTemplate.Null) { assetID = 0x02000001u, PositionX = 1.0f };
        legacySrcOnly.SetGame(GameVersion.BFBB);
        var legacyDstOnly = new AssetSIMP("LEGACY_DST_ONLY", SharpDX.Vector3.Zero, AssetTemplate.Null) { assetID = 0x02000002u, PositionX = 2.0f };
        legacyDstOnly.SetGame(GameVersion.BFBB);
        var legacyModSrc = new AssetSIMP("LEGACY_MOD", SharpDX.Vector3.Zero, AssetTemplate.Null) { assetID = 0x02000003u, PositionX = 1.0f };
        legacyModSrc.SetGame(GameVersion.BFBB);
        var legacyModDst = new AssetSIMP("LEGACY_MOD", SharpDX.Vector3.Zero, AssetTemplate.Null) { assetID = 0x02000003u, PositionX = 4.0f };
        legacyModDst.SetGame(GameVersion.BFBB);
        var legacySameSrc = new AssetSIMP("LEGACY_SAME", SharpDX.Vector3.Zero, AssetTemplate.Null) { assetID = 0x02000004u, PositionX = 5.0f };
        legacySameSrc.SetGame(GameVersion.BFBB);
        var legacySameDst = new AssetSIMP("LEGACY_SAME", SharpDX.Vector3.Zero, AssetTemplate.Null) { assetID = 0x02000004u, PositionX = 5.0f };
        legacySameDst.SetGame(GameVersion.BFBB);

        source.AddNewAssetHost(AssetHost.FromEvilHop(evilSrcOnly, GameVersion.BFBB, Platform.GameCube), srcLayer);
        source.AddNewAssetHost(AssetHost.FromEvilHop(evilModSrc, GameVersion.BFBB, Platform.GameCube), srcLayer);
        source.AddNewAssetHost(AssetHost.FromEvilHop(evilSameSrc, GameVersion.BFBB, Platform.GameCube), srcLayer);
        source.AddNewAssetHost(AssetHost.FromLegacy(legacySrcOnly, Platform.GameCube), srcLayer);
        source.AddNewAssetHost(AssetHost.FromLegacy(legacyModSrc, Platform.GameCube), srcLayer);
        source.AddNewAssetHost(AssetHost.FromLegacy(legacySameSrc, Platform.GameCube), srcLayer);

        destination.AddNewAssetHost(AssetHost.FromEvilHop(evilDstOnly, GameVersion.BFBB, Platform.GameCube), dstLayer);
        destination.AddNewAssetHost(AssetHost.FromEvilHop(evilModDst, GameVersion.BFBB, Platform.GameCube), dstLayer);
        destination.AddNewAssetHost(AssetHost.FromEvilHop(evilSameDst, GameVersion.BFBB, Platform.GameCube), dstLayer);
        destination.AddNewAssetHost(AssetHost.FromLegacy(legacyDstOnly, Platform.GameCube), dstLayer);
        destination.AddNewAssetHost(AssetHost.FromLegacy(legacyModDst, Platform.GameCube), dstLayer);
        destination.AddNewAssetHost(AssetHost.FromLegacy(legacySameDst, Platform.GameCube), dstLayer);

        ArchiveComparisonResult comparison = ArchiveComparer.CompareArchives(source, destination);
        string report = ArchiveComparerCoordinator.BuildReport(comparison);

        Assert.Contains("Assets present in source but not destination (2)", report);
        Assert.Contains("01000001 [CameraCurve] EVIL_SRC_ONLY", report);
        Assert.Contains("02000001 [SimpleObject] LEGACY_SRC_ONLY", report);

        Assert.Contains("Assets present in destination but not source (2)", report);
        Assert.Contains("01000002 [CameraCurve] EVIL_DST_ONLY", report);
        Assert.Contains("02000002 [SimpleObject] LEGACY_DST_ONLY", report);

        Assert.Contains("Assets present in both with modified data (2)", report);
        Assert.Contains("01000003 [CameraCurve] EVIL_MOD", report);
        Assert.Contains("02000003 [SimpleObject] LEGACY_MOD", report);

        Assert.Contains("Assets present in both with identical data (2)", report);
        Assert.Contains("01000004 [CameraCurve] EVIL_SAME", report);
        Assert.Contains("02000004 [SimpleObject] LEGACY_SAME", report);
    }

    [Fact]
    public void BuildReport_ThrowsArgumentNullException_WhenHostAndLegacyAssetAreBothNull()
    {
        var emptyEntry = new ArchiveAssetComparison((AssetHost)null, null, null, null);

        var onlyInSource = new ArchiveComparisonResult([emptyEntry], [], [], []);
        Assert.Throws<ArgumentNullException>((Action)(() => ArchiveComparerCoordinator.BuildReport(onlyInSource)));

        var onlyInDest = new ArchiveComparisonResult([], [emptyEntry], [], []);
        Assert.Throws<ArgumentNullException>((Action)(() => ArchiveComparerCoordinator.BuildReport(onlyInDest)));

        var identical = new ArchiveComparisonResult([], [], [emptyEntry], []);
        Assert.Throws<ArgumentNullException>((Action)(() => ArchiveComparerCoordinator.BuildReport(identical)));

        var modified = new ArchiveComparisonResult([], [], [], [emptyEntry]);
        Assert.Throws<ArgumentNullException>((Action)(() => ArchiveComparerCoordinator.BuildReport(modified)));
    }

    [Theory]
    [InlineData(false, CloseReason.None, ArchiveComparerCloseAction.AllowClose)]
    [InlineData(false, CloseReason.WindowsShutDown, ArchiveComparerCloseAction.AllowClose)]
    [InlineData(false, CloseReason.MdiFormClosing, ArchiveComparerCloseAction.AllowClose)]
    [InlineData(false, CloseReason.UserClosing, ArchiveComparerCloseAction.AllowClose)]
    [InlineData(false, CloseReason.TaskManagerClosing, ArchiveComparerCloseAction.AllowClose)]
    [InlineData(false, CloseReason.FormOwnerClosing, ArchiveComparerCloseAction.AllowClose)]
    [InlineData(false, CloseReason.ApplicationExitCall, ArchiveComparerCloseAction.AllowClose)]
    [InlineData(true, CloseReason.UserClosing, ArchiveComparerCloseAction.CancelOperationAndDeferClose)]
    [InlineData(true, CloseReason.WindowsShutDown, ArchiveComparerCloseAction.CancelOperationAndAllowClose)]
    [InlineData(true, CloseReason.TaskManagerClosing, ArchiveComparerCloseAction.CancelOperationAndAllowClose)]
    [InlineData(true, CloseReason.ApplicationExitCall, ArchiveComparerCloseAction.CancelOperationAndAllowClose)]
    [InlineData(true, CloseReason.FormOwnerClosing, ArchiveComparerCloseAction.CancelOperationAndAllowClose)]
    [InlineData(true, CloseReason.MdiFormClosing, ArchiveComparerCloseAction.CancelOperationAndAllowClose)]
    [InlineData(true, CloseReason.None, ArchiveComparerCloseAction.CancelOperationAndAllowClose)]
    public void EvaluateCloseAction_MatchesPolicyAcrossAllCloseReasons(
        bool isOperationRunning,
        CloseReason closeReason,
        ArchiveComparerCloseAction expected)
    {
        Assert.Equal(expected, ArchiveComparerCoordinator.EvaluateCloseAction(isOperationRunning, closeReason));
    }

    private sealed class TrackingDisposable : IDisposable
    {
        public int DisposeCount { get; private set; }
        public void Dispose() => DisposeCount++;
    }

    [Fact]
    public async Task EditorLifecycleHelper_CancelActiveOperations_PreservesTrackedResourcesUntilCompleteCloseOrDispose()
    {
        var ct = TestContext.Current.CancellationToken;
        using var lifecycle = new EditorLifecycleHelper();
        var runner = lifecycle.Track(new AsyncOperationRunner());
        var coordinator = lifecycle.Track(new AsyncProgressCoordinator(sharedRunner: runner));
        var trackedResource = lifecycle.Track(new TrackingDisposable());
        int confirmedCloseCount = 0;
        lifecycle.OnConfirmedClose(() => confirmedCloseCount++);

        var operationStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var operationTask = coordinator.RunAsync(
            "Saving Delta Archive",
            async (_, token) =>
            {
                operationStarted.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token).ConfigureAwait(false);
            },
            cancellationToken: ct);

        await operationStarted.Task.WaitAsync(TimeSpan.FromSeconds(30), ct);
        Assert.True(coordinator.IsRunning);

        // Deferring user close cancels active operations without tearing down tracked resources.
        lifecycle.CancelActiveOperations();
        Assert.False(lifecycle.CompleteClose(cancelled: true));

        AsyncProgressResult<bool> result = await operationTask;
        Assert.True(result.Executed);
        Assert.True(result.Canceled);
        Assert.False(coordinator.IsRunning);
        Assert.False(lifecycle.IsClosed);
        Assert.Equal(0, trackedResource.DisposeCount);
        Assert.Equal(0, confirmedCloseCount);

        // Final close disposes tracked resources exactly once, and subsequent Dispose() is idempotent.
        Assert.True(lifecycle.CompleteClose(cancelled: false));
        Assert.True(lifecycle.IsClosed);
        Assert.Equal(1, trackedResource.DisposeCount);
        Assert.Equal(1, confirmedCloseCount);

        lifecycle.Dispose();
        Assert.Equal(1, trackedResource.DisposeCount);
        Assert.Equal(1, confirmedCloseCount);
    }

    [Fact]
    public void EditorLifecycleHelper_DisposeWithoutClose_DisposesTrackedResourcesIdempotently()
    {
        var lifecycle = new EditorLifecycleHelper();
        var runner = lifecycle.Track(new AsyncOperationRunner());
        var coordinator = lifecycle.Track(new AsyncProgressCoordinator(sharedRunner: runner));
        var trackedResource = lifecycle.Track(new TrackingDisposable());
        int confirmedCloseCount = 0;
        lifecycle.OnConfirmedClose(() => confirmedCloseCount++);

        lifecycle.Dispose();

        Assert.True(lifecycle.IsClosed);
        Assert.Equal(1, trackedResource.DisposeCount);
        Assert.Equal(1, confirmedCloseCount);
        Assert.False(lifecycle.CompleteClose(cancelled: false));
        Assert.False(coordinator.IsRunning);

        lifecycle.Dispose();
        Assert.Equal(1, trackedResource.DisposeCount);
        Assert.Equal(1, confirmedCloseCount);
    }

    private static Archive CreateTestArchive()
    {
        var archive = new Archive(
            Platform.GameCube,
            GameVersion.BFBB,
            DateTime.UnixEpoch,
            "test-date",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false);
        archive.AddLayer();
        return archive;
    }

    private static (Archive Source, Archive Destination) CreateComparisonArchivePair()
    {
        var source = CreateTestArchive();
        var destination = CreateTestArchive();

        // Source-only (tombstones in delta)
        source.AddNewAssetHost(AssetHost.FromEvilHop(new CameraCurveAsset { Id = new AssetId(0x61000001u), Name = "EVIL_SRC_ONLY" }, GameVersion.BFBB, Platform.GameCube), 0);
        var legacySrcOnly = new AssetSIMP("LEGACY_SRC_ONLY", SharpDX.Vector3.Zero, AssetTemplate.Null) { assetID = 0x62000001u, PositionX = 1.0f };
        legacySrcOnly.SetGame(GameVersion.BFBB);
        source.AddNewAssetHost(AssetHost.FromLegacy(legacySrcOnly, Platform.GameCube), 0);

        // Destination-only
        destination.AddNewAssetHost(AssetHost.FromEvilHop(new CameraCurveAsset { Id = new AssetId(0x61000002u), Name = "EVIL_DST_ONLY" }, GameVersion.BFBB, Platform.GameCube), 0);
        var legacyDstOnly = new AssetSIMP("LEGACY_DST_ONLY", SharpDX.Vector3.Zero, AssetTemplate.Null) { assetID = 0x62000002u, PositionX = 2.0f };
        legacyDstOnly.SetGame(GameVersion.BFBB);
        destination.AddNewAssetHost(AssetHost.FromLegacy(legacyDstOnly, Platform.GameCube), 0);

        // Modified
        source.AddNewAssetHost(AssetHost.FromEvilHop(new CameraCurveAsset { Id = new AssetId(0x61000003u), Name = "EVIL_MOD", TransitionTime = 1.0f }, GameVersion.BFBB, Platform.GameCube), 0);
        destination.AddNewAssetHost(AssetHost.FromEvilHop(new CameraCurveAsset { Id = new AssetId(0x61000003u), Name = "EVIL_MOD", TransitionTime = 3.5f }, GameVersion.BFBB, Platform.GameCube), 0);
        var legacyModSrc = new AssetSIMP("LEGACY_MOD", SharpDX.Vector3.Zero, AssetTemplate.Null) { assetID = 0x62000003u, PositionX = 1.0f };
        legacyModSrc.SetGame(GameVersion.BFBB);
        var legacyModDst = new AssetSIMP("LEGACY_MOD", SharpDX.Vector3.Zero, AssetTemplate.Null) { assetID = 0x62000003u, PositionX = 4.5f };
        legacyModDst.SetGame(GameVersion.BFBB);
        source.AddNewAssetHost(AssetHost.FromLegacy(legacyModSrc, Platform.GameCube), 0);
        destination.AddNewAssetHost(AssetHost.FromLegacy(legacyModDst, Platform.GameCube), 0);

        // Identical (omitted from delta)
        source.AddNewAssetHost(AssetHost.FromEvilHop(new CameraCurveAsset { Id = new AssetId(0x61000004u), Name = "EVIL_SAME", TransitionTime = 2.0f }, GameVersion.BFBB, Platform.GameCube), 0);
        destination.AddNewAssetHost(AssetHost.FromEvilHop(new CameraCurveAsset { Id = new AssetId(0x61000004u), Name = "EVIL_SAME", TransitionTime = 2.0f }, GameVersion.BFBB, Platform.GameCube), 0);
        var legacySameSrc = new AssetSIMP("LEGACY_SAME", SharpDX.Vector3.Zero, AssetTemplate.Null) { assetID = 0x62000004u, PositionX = 5.0f };
        legacySameSrc.SetGame(GameVersion.BFBB);
        var legacySameDst = new AssetSIMP("LEGACY_SAME", SharpDX.Vector3.Zero, AssetTemplate.Null) { assetID = 0x62000004u, PositionX = 5.0f };
        legacySameDst.SetGame(GameVersion.BFBB);
        source.AddNewAssetHost(AssetHost.FromLegacy(legacySameSrc, Platform.GameCube), 0);
        destination.AddNewAssetHost(AssetHost.FromLegacy(legacySameDst, Platform.GameCube), 0);

        return (source, destination);
    }

    private sealed record CapturedDeltaEntry(uint AssetID, AssetType AssetType, string AssetName, byte[] Data);

    private static List<CapturedDeltaEntry> CaptureDeltaEntries(Archive delta) =>
        delta.Hosts
            .OrderBy(h => h.AssetID)
            .Select(h => new CapturedDeltaEntry(
                h.AssetID,
                h.AssetType,
                h.AssetName,
                h.ToAssetRecord(delta.Game, delta.Platform).Data))
            .ToList();

    private static void AssertDeltaEntriesEqual(IReadOnlyList<CapturedDeltaEntry> expected, IReadOnlyList<CapturedDeltaEntry> actual)
    {
        Assert.Equal(expected.Count, actual.Count);
        for (int i = 0; i < expected.Count; i++)
        {
            Assert.Equal(expected[i].AssetID, actual[i].AssetID);
            Assert.Equal(expected[i].AssetType, actual[i].AssetType);
            Assert.Equal(expected[i].AssetName, actual[i].AssetName);
            Assert.Equal(expected[i].Data, actual[i].Data);
        }
    }

    [Fact]
    public async Task ArchiveComparerSession_CompareAndSaveDelta_ReusedDeltaMatchesFreshDeltaAcrossEvilHopAndLegacyAssets()
    {
        var ct = TestContext.Current.CancellationToken;
        (Archive source, Archive destination) = CreateComparisonArchivePair();
        using var runner = new AsyncOperationRunner();
        using var coordinator = new AsyncProgressCoordinator(sharedRunner: runner);
        using var session = new ArchiveComparerSession();

        try
        {
            using Archive freshDelta = ArchiveComparer.CreateDeltaArchive(source, destination);
            List<CapturedDeltaEntry> expectedEntries = CaptureDeltaEntries(freshDelta);

            AsyncProgressResult<ArchiveComparisonExecutionResult> compareResult =
                await session.RunCompareAsync(coordinator, source, destination, cancellationToken: ct);

            Assert.True(compareResult.Succeeded);
            Assert.True(session.HasCachedComparison);
            Assert.Contains("Assets present in source but not destination (2)", compareResult.Value.Report);
            Assert.Contains("Assets present in destination but not source (2)", compareResult.Value.Report);
            Assert.Contains("Assets present in both with modified data (2)", compareResult.Value.Report);
            Assert.Contains("Assets present in both with identical data (2)", compareResult.Value.Report);

            List<CapturedDeltaEntry> firstCachedEntries = null;
            AsyncProgressResult<ArchiveDeltaExecutionResult> firstSave =
                await session.RunSaveDeltaAsync(
                    coordinator,
                    source,
                    destination,
                    (delta, _) => firstCachedEntries = CaptureDeltaEntries(delta),
                    cancellationToken: ct);

            Assert.True(firstSave.Succeeded);
            Assert.True(firstSave.Value.UsedCachedComparison);
            Assert.NotNull(firstCachedEntries);
            AssertDeltaEntriesEqual(expectedEntries, firstCachedEntries);

            // Second Save Delta reuses the same cached comparison cleanly and produces identical output.
            List<CapturedDeltaEntry> secondCachedEntries = null;
            AsyncProgressResult<ArchiveDeltaExecutionResult> secondSave =
                await session.RunSaveDeltaAsync(
                    coordinator,
                    source,
                    destination,
                    (delta, _) => secondCachedEntries = CaptureDeltaEntries(delta),
                    cancellationToken: ct);

            Assert.True(secondSave.Succeeded);
            Assert.True(secondSave.Value.UsedCachedComparison);
            Assert.NotNull(secondCachedEntries);
            AssertDeltaEntriesEqual(expectedEntries, secondCachedEntries);
        }
        finally
        {
            source.Dispose();
            destination.Dispose();
        }
    }

    [Fact]
    public async Task ArchiveComparerSession_InvalidatesOnSelectionChangeSwappedDirectionAndRecompare()
    {
        var ct = TestContext.Current.CancellationToken;
        (Archive source, Archive destination) = CreateComparisonArchivePair();
        Archive third = CreateTestArchive();
        using var runner = new AsyncOperationRunner();
        using var coordinator = new AsyncProgressCoordinator(sharedRunner: runner);
        using var session = new ArchiveComparerSession();

        try
        {
            var thirdAsset = new AssetSIMP("THIRD_ONLY", SharpDX.Vector3.Zero, AssetTemplate.Null) { assetID = 0x63000001u, PositionX = 7.0f };
            thirdAsset.SetGame(GameVersion.BFBB);
            third.AddNewAssetHost(AssetHost.FromLegacy(thirdAsset, Platform.GameCube), 0);

            var compareResult = await session.RunCompareAsync(coordinator, source, destination, cancellationToken: ct);
            Assert.True(compareResult.Succeeded);
            Assert.True(session.HasCachedComparison);

            // Swapped direction must miss the cache and produce the reverse delta.
            Assert.False(session.TryGetCachedComparison(destination, source, out _, out _));

            List<CapturedDeltaEntry> swappedEntries = null;
            var swappedSave = await session.RunSaveDeltaAsync(
                coordinator,
                destination,
                source,
                (delta, _) => swappedEntries = CaptureDeltaEntries(delta),
                cancellationToken: ct);

            Assert.True(swappedSave.Succeeded);
            Assert.False(swappedSave.Value.UsedCachedComparison);
            using (Archive expectedSwapped = ArchiveComparer.CreateDeltaArchive(destination, source))
                AssertDeltaEntriesEqual(CaptureDeltaEntries(expectedSwapped), swappedEntries);

            // Now (destination, source) is cached, while (source, third) misses.
            Assert.True(session.TryGetCachedComparison(destination, source, out _, out _));
            Assert.False(session.TryGetCachedComparison(source, third, out _, out _));

            // Re-compare immediately invalidates the prior cache before execution completes.
            long versionBefore = session.Version;
            long prepareVersion = session.PrepareComparison(source, third, out _, out _);
            Assert.True(prepareVersion > versionBefore);
            Assert.False(session.HasCachedComparison);
            Assert.False(session.TryGetCachedComparison(destination, source, out _, out _));
        }
        finally
        {
            source.Dispose();
            destination.Dispose();
            third.Dispose();
        }
    }

    [Fact]
    public async Task ArchiveComparerSession_InvalidatesOnArchiveMutationInFlightMutationAndDisposal()
    {
        var ct = TestContext.Current.CancellationToken;
        (Archive source, Archive destination) = CreateComparisonArchivePair();
        using var runner = new AsyncOperationRunner();
        using var coordinator = new AsyncProgressCoordinator(sharedRunner: runner);
        using var session = new ArchiveComparerSession();

        try
        {
            var initialCompare = await session.RunCompareAsync(coordinator, source, destination, cancellationToken: ct);
            Assert.True(initialCompare.Succeeded);
            Assert.True(session.HasCachedComparison);

            // 1. Structural mutation (adding an asset) invalidates cache automatically via Archive.Subscriber.
            var addedAsset = new AssetSIMP("NEW_DST_ASSET", SharpDX.Vector3.Zero, AssetTemplate.Null) { assetID = 0x64000001u, PositionX = 9.0f };
            addedAsset.SetGame(GameVersion.BFBB);
            destination.AddNewAssetHost(AssetHost.FromLegacy(addedAsset, Platform.GameCube), 0);

            Assert.False(session.HasCachedComparison);

            List<CapturedDeltaEntry> postAddEntries = null;
            var postAddSave = await session.RunSaveDeltaAsync(
                coordinator,
                source,
                destination,
                (delta, _) => postAddEntries = CaptureDeltaEntries(delta),
                cancellationToken: ct);

            Assert.True(postAddSave.Succeeded);
            Assert.False(postAddSave.Value.UsedCachedComparison);
            Assert.Contains(postAddEntries, e => e.AssetID == 0x64000001u);

            // Subsequent Save Delta without further mutation hits the cache populated by Save Delta.
            var secondSave = await session.RunSaveDeltaAsync(
                coordinator,
                source,
                destination,
                (_, _) => { },
                cancellationToken: ct);
            Assert.True(secondSave.Succeeded);
            Assert.True(secondSave.Value.UsedCachedComparison);

            // 2. Structural removal invalidates cache automatically.
            destination.RemoveAsset(0x64000001u);
            Assert.False(session.HasCachedComparison);

            // 3. Explicit Invalidate (modeling in-place property edit) invalidates cache.
            await session.RunCompareAsync(coordinator, source, destination, cancellationToken: ct);
            Assert.True(session.HasCachedComparison);
            ((CameraCurveAsset)destination.GetHost(0x61000004u).EvilHopAsset).TransitionTime = 42.0f;
            session.Invalidate();
            Assert.False(session.HasCachedComparison);

            List<CapturedDeltaEntry> postEditEntries = null;
            var postEditSave = await session.RunSaveDeltaAsync(
                coordinator,
                source,
                destination,
                (delta, _) => postEditEntries = CaptureDeltaEntries(delta),
                cancellationToken: ct);
            Assert.True(postEditSave.Succeeded);
            Assert.False(postEditSave.Value.UsedCachedComparison);
            Assert.Contains(postEditEntries, e => e.AssetID == 0x61000004u);

            // 4. Mutation while comparison is in flight prevents stale result from being cached.
            long captureVersion = session.PrepareComparison(source, destination, out var srcInput, out var dstInput);
            ArchiveComparisonExecutionResult computed = ArchiveComparerSession.ExecuteComparison(srcInput, dstInput, ct);
            session.Invalidate(); // simulates mutation occurring before onSuccess commits
            Assert.False(session.TryStoreComparison(captureVersion, source, destination, computed.DestinationSnapshot, computed.Comparison));
            Assert.False(session.HasCachedComparison);

            // 5. Disposing a tracked archive invalidates the cache.
            await session.RunCompareAsync(coordinator, source, destination, cancellationToken: ct);
            Assert.True(session.HasCachedComparison);
            destination.Dispose();
            Assert.False(session.HasCachedComparison);
            Assert.False(session.TryGetCachedComparison(source, destination, out _, out _));
        }
        finally
        {
            source.Dispose();
            destination.Dispose();
        }
    }

    [Fact]
    public async Task ArchiveComparerSession_AsyncCancellationAndDispose_AreNonBlockingAndLifecycleSafe()
    {
        var ct = TestContext.Current.CancellationToken;
        (Archive source, Archive destination) = CreateComparisonArchivePair();
        using var runner = new AsyncOperationRunner();
        using var coordinator = new AsyncProgressCoordinator(sharedRunner: runner);
        var session = new ArchiveComparerSession();

        try
        {
            // Pre-canceled token cancels immediately without populating cache.
            using (var preCanceled = new CancellationTokenSource())
            {
                preCanceled.Cancel();
                var canceledCompare = await session.RunCompareAsync(
                    coordinator,
                    source,
                    destination,
                    cancellationToken: preCanceled.Token);
                Assert.True(canceledCompare.Executed);
                Assert.True(canceledCompare.Canceled);
                Assert.False(session.HasCachedComparison);
            }

            // Mid-operation cancellation using non-blocking TaskCompletionSource + WaitAsync.
            var saveEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var cancelSignaled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var midCts = CancellationTokenSource.CreateLinkedTokenSource(ct);

            var runningSaveTask = session.RunSaveDeltaAsync(
                coordinator,
                source,
                destination,
                async (_, token) =>
                {
                    saveEntered.TrySetResult();
                    await cancelSignaled.Task.WaitAsync(token).ConfigureAwait(false);
                },
                cancellationToken: midCts.Token);

            await saveEntered.Task.WaitAsync(TimeSpan.FromSeconds(30), ct);
            Assert.True(coordinator.IsRunning);

            midCts.Cancel();

            var midCanceledResult = await runningSaveTask.WaitAsync(TimeSpan.FromSeconds(30), ct);
            Assert.True(midCanceledResult.Executed);
            Assert.True(midCanceledResult.Canceled);
            Assert.False(coordinator.IsRunning);
            Assert.False(session.HasCachedComparison);

            // Populate cache, then verify Dispose clears cache, detaches subscriptions, and rejects new work.
            var goodCompare = await session.RunCompareAsync(coordinator, source, destination, cancellationToken: ct);
            Assert.True(goodCompare.Succeeded);
            Assert.True(session.HasCachedComparison);

            session.Dispose();
            Assert.False(session.HasCachedComparison);
            Assert.False(session.TryGetCachedComparison(source, destination, out _, out _));
            Assert.Throws<ObjectDisposedException>(() => session.PrepareComparison(source, destination, out _, out _));

            // Mutating archives after session disposal must not throw.
            var afterDisposeAsset = new AssetSIMP("AFTER_DISPOSE", SharpDX.Vector3.Zero, AssetTemplate.Null) { assetID = 0x65000001u, PositionX = 1.0f };
            afterDisposeAsset.SetGame(GameVersion.BFBB);
            source.AddNewAssetHost(AssetHost.FromLegacy(afterDisposeAsset, Platform.GameCube), 0);
        }
        finally
        {
            session.Dispose();
            source.Dispose();
            destination.Dispose();
        }
    }

    [Fact]
    public void ArchiveComparerSession_LightweightInputCaptureAndCachedSaveDelta_AvoidUiSerializationAndRepeatAllocations()
    {
        var ct = TestContext.Current.CancellationToken;
        const int assetCount = 120;
        const int payloadBytes = 4096;

        static byte[] MakePayload(int size, byte seed)
        {
            byte[] buf = new byte[size];
            for (int i = 0; i < size; i += 64)
                buf[i] = (byte)(seed + (i >> 6));
            return buf;
        }

        var source = CreateTestArchive();
        var destination = CreateTestArchive();

        for (int i = 0; i < assetCount; i++)
        {
            uint id = 0x70000000u + (uint)i;
            byte[] srcData = MakePayload(payloadBytes, (byte)(i & 0xFF));
            byte[] dstData = i < 10
                ? MakePayload(payloadBytes, (byte)((i + 100) & 0xFF)) // 10 modified
                : (byte[])srcData.Clone();                             // 110 identical

            source.AddNewAsset(new AssetGeneric($"ASSET_{i}", AssetType.RawImage, srcData) { assetID = id }, 0);
            destination.AddNewAsset(new AssetGeneric($"ASSET_{i}", AssetType.RawImage, dstData) { assetID = id }, 0);
        }

        try
        {
            // Warm up JIT
            var warmInputSrc = ArchiveComparisonSnapshot.CaptureInput(source);
            var warmInputDst = ArchiveComparisonSnapshot.CaptureInput(destination);
            var warmCompare = ArchiveComparerSession.ExecuteComparison(warmInputSrc, warmInputDst, ct);
            ArchiveComparerSession.ExecuteSaveDelta(warmCompare.DestinationSnapshot, warmCompare.Comparison, null, null, (_, _) => { }, ct);

            // 1. UI-thread CaptureInput must allocate a tiny fraction of full ArchiveComparisonSnapshot.Capture.
            long beforeFullCapture = GC.GetAllocatedBytesForCurrentThread();
            _ = ArchiveComparisonSnapshot.Capture(source);
            _ = ArchiveComparisonSnapshot.Capture(destination);
            long fullCaptureAlloc = GC.GetAllocatedBytesForCurrentThread() - beforeFullCapture;

            long beforeLightCapture = GC.GetAllocatedBytesForCurrentThread();
            var srcInput = ArchiveComparisonSnapshot.CaptureInput(source);
            var dstInput = ArchiveComparisonSnapshot.CaptureInput(destination);
            long lightCaptureAlloc = GC.GetAllocatedBytesForCurrentThread() - beforeLightCapture;

            Assert.True(
                lightCaptureAlloc * 20 < fullCaptureAlloc,
                $"Expected lightweight UI-thread CaptureInput ({lightCaptureAlloc:N0} B) to allocate <5% of full Capture ({fullCaptureAlloc:N0} B).");

            // 2. Cached Save Delta must allocate strictly less than uncached Save Delta (no repeat serialization/comparison).
            var compareExec = ArchiveComparerSession.ExecuteComparison(srcInput, dstInput, ct);

            long beforeUncachedDelta = GC.GetAllocatedBytesForCurrentThread();
            var uncachedResult = ArchiveComparerSession.ExecuteSaveDelta(null, null, srcInput, dstInput, (_, _) => { }, ct);
            long uncachedDeltaAlloc = GC.GetAllocatedBytesForCurrentThread() - beforeUncachedDelta;

            long beforeCachedDelta = GC.GetAllocatedBytesForCurrentThread();
            var cachedResult = ArchiveComparerSession.ExecuteSaveDelta(compareExec.DestinationSnapshot, compareExec.Comparison, null, null, (_, _) => { }, ct);
            long cachedDeltaAlloc = GC.GetAllocatedBytesForCurrentThread() - beforeCachedDelta;

            Assert.False(uncachedResult.UsedCachedComparison);
            Assert.True(cachedResult.UsedCachedComparison);
            Assert.True(
                cachedDeltaAlloc * 5 < uncachedDeltaAlloc,
                $"Expected cached Save Delta ({cachedDeltaAlloc:N0} B) to allocate <20% of uncached Save Delta ({uncachedDeltaAlloc:N0} B).");
        }
        finally
        {
            source.Dispose();
            destination.Dispose();
        }
    }

    [Fact]
    public async Task ArchiveComparerSession_RunCompareAsync_SkipsCacheAndOnSuccessWhenCanCommitResultReturnsFalse()
    {
        var ct = TestContext.Current.CancellationToken;
        (Archive source, Archive destination) = CreateComparisonArchivePair();
        using var runner = new AsyncOperationRunner();
        using var coordinator = new AsyncProgressCoordinator(sharedRunner: runner);
        using var session = new ArchiveComparerSession();

        try
        {
            bool onSuccessCalled = false;
            var result = await session.RunCompareAsync(
                coordinator,
                source,
                destination,
                canCommitResult: () => false,
                onSuccess: _ => onSuccessCalled = true,
                cancellationToken: ct);

            Assert.True(result.Succeeded);
            Assert.False(onSuccessCalled);
            Assert.False(session.HasCachedComparison);
            Assert.False(session.TryGetCachedComparison(source, destination, out _, out _));
        }
        finally
        {
            source.Dispose();
            destination.Dispose();
        }
    }

    [Fact]
    public async Task ArchiveComparerSession_RunSaveDeltaAsync_InvokesOnSuccessWithoutCachingWhenCanCommitCacheReturnsFalse()
    {
        var ct = TestContext.Current.CancellationToken;
        (Archive source, Archive destination) = CreateComparisonArchivePair();
        using var runner = new AsyncOperationRunner();
        using var coordinator = new AsyncProgressCoordinator(sharedRunner: runner);
        using var session = new ArchiveComparerSession();

        try
        {
            bool onSuccessCalled = false;
            List<CapturedDeltaEntry> savedEntries = null;

            var result = await session.RunSaveDeltaAsync(
                coordinator,
                source,
                destination,
                (delta, _) => savedEntries = CaptureDeltaEntries(delta),
                canCommitCache: () => false,
                onSuccess: _ => onSuccessCalled = true,
                cancellationToken: ct);

            Assert.True(result.Succeeded);
            Assert.False(result.Value.UsedCachedComparison);
            Assert.NotNull(savedEntries);
            Assert.True(onSuccessCalled);
            Assert.False(session.HasCachedComparison);
            Assert.False(session.TryGetCachedComparison(source, destination, out _, out _));
        }
        finally
        {
            source.Dispose();
            destination.Dispose();
        }
    }

    [Fact]
    public async Task ArchiveComparerSession_DisposingTrackedArchiveWithMultipleHosts_ClearsTrackingAndDetachesSurvivingArchive()
    {
        var ct = TestContext.Current.CancellationToken;
        (Archive source, Archive destination) = CreateComparisonArchivePair();
        using var runner = new AsyncOperationRunner();
        using var coordinator = new AsyncProgressCoordinator(sharedRunner: runner);
        using var session = new ArchiveComparerSession();

        try
        {
            Assert.True(destination.Hosts.Count() > 1);

            var compareResult = await session.RunCompareAsync(coordinator, source, destination, cancellationToken: ct);
            Assert.True(compareResult.Succeeded);
            Assert.True(session.HasCachedComparison);

            var trackedBefore = session.GetTrackedArchives();
            Assert.Same(source, trackedBefore.Source);
            Assert.Same(destination, trackedBefore.Destination);

            var disposeException = Record.Exception(() => destination.Dispose());
            Assert.Null(disposeException);

            Assert.False(session.HasCachedComparison);
            var trackedAfter = session.GetTrackedArchives();
            Assert.Null(trackedAfter.Source);
            Assert.Null(trackedAfter.Destination);

            long versionAfterDisposal = session.Version;
            var survivingMutation = new AssetSIMP("SURVIVING_MUTATION", SharpDX.Vector3.Zero, AssetTemplate.Null) { assetID = 0x66000001u, PositionX = 2.0f };
            survivingMutation.SetGame(GameVersion.BFBB);
            source.AddNewAssetHost(AssetHost.FromLegacy(survivingMutation, Platform.GameCube), 0);
            source.RemoveAsset(0x66000001u);

            Assert.Equal(versionAfterDisposal, session.Version);
        }
        finally
        {
            source.Dispose();
            destination.Dispose();
        }
    }

    [Fact]
    public void AssetRepository_Dispose_DoesNotThrowWhenSubscribersUnsubscribeMidDisposal()
    {
        var repository = new AssetRepository(Platform.GameCube);
        repository.Add(
            new AssetGeneric("FIRST", AssetType.Texture, [1]) { assetID = 0x71000001u },
            new AssetGeneric("SECOND", AssetType.Texture, [2]) { assetID = 0x71000002u });

        int assetRemovedCount = 0;
        int hostRemovedCount = 0;
        AssetRepository.AssetRemovedHandler assetHandler = null;
        AssetRepository.HostRemovedHandler hostHandler = null;

        assetHandler = (_, _) =>
        {
            assetRemovedCount++;
            repository.AssetRemoved -= assetHandler;
        };
        hostHandler = (_, _) =>
        {
            hostRemovedCount++;
            repository.HostRemoved -= hostHandler;
        };

        repository.AssetRemoved += assetHandler;
        repository.HostRemoved += hostHandler;

        var ex = Record.Exception(() => repository.Dispose());
        Assert.Null(ex);
        Assert.Equal(1, assetRemovedCount);
        Assert.Equal(1, hostRemovedCount);
    }

    [Fact]
    public async Task ArchiveComparerExecutor_AndSession_SyncAndAsyncDeltaPathsMatchAndHonorCancellation()
    {
        var ct = TestContext.Current.CancellationToken;
        (Archive source, Archive destination) = CreateComparisonArchivePair();

        try
        {
            var srcInput = ArchiveComparisonSnapshot.CaptureInput(source);
            var dstInput = ArchiveComparisonSnapshot.CaptureInput(destination);
            var comparisonExec = ArchiveComparerExecutor.ExecuteComparison(srcInput, dstInput, ct);

            List<CapturedDeltaEntry> execSyncUncached = null;
            List<CapturedDeltaEntry> execAsyncUncached = null;
            List<CapturedDeltaEntry> sessionSyncUncached = null;
            List<CapturedDeltaEntry> sessionAsyncUncached = null;
            List<CapturedDeltaEntry> execSyncCached = null;
            List<CapturedDeltaEntry> execAsyncCached = null;

            var r1 = ArchiveComparerExecutor.ExecuteSaveDelta(null, null, srcInput, dstInput, (d, _) => execSyncUncached = CaptureDeltaEntries(d), ct);
            var r2 = await ArchiveComparerExecutor.ExecuteSaveDeltaAsync(null, null, srcInput, dstInput, (d, _) =>
            {
                execAsyncUncached = CaptureDeltaEntries(d);
                return Task.CompletedTask;
            }, ct);
            var r3 = ArchiveComparerSession.ExecuteSaveDelta(null, null, srcInput, dstInput, (d, _) => sessionSyncUncached = CaptureDeltaEntries(d), ct);
            var r4 = await ArchiveComparerSession.ExecuteSaveDeltaAsync(null, null, srcInput, dstInput, (d, _) =>
            {
                sessionAsyncUncached = CaptureDeltaEntries(d);
                return Task.CompletedTask;
            }, ct);
            var r5 = ArchiveComparerExecutor.ExecuteSaveDelta(comparisonExec.DestinationSnapshot, comparisonExec.Comparison, null, null, (d, _) => execSyncCached = CaptureDeltaEntries(d), ct);
            var r6 = await ArchiveComparerExecutor.ExecuteSaveDeltaAsync(comparisonExec.DestinationSnapshot, comparisonExec.Comparison, null, null, (d, _) =>
            {
                execAsyncCached = CaptureDeltaEntries(d);
                return Task.CompletedTask;
            }, ct);

            Assert.False(r1.UsedCachedComparison);
            Assert.False(r2.UsedCachedComparison);
            Assert.False(r3.UsedCachedComparison);
            Assert.False(r4.UsedCachedComparison);
            Assert.True(r5.UsedCachedComparison);
            Assert.True(r6.UsedCachedComparison);

            AssertDeltaEntriesEqual(execSyncUncached, execAsyncUncached);
            AssertDeltaEntriesEqual(execSyncUncached, sessionSyncUncached);
            AssertDeltaEntriesEqual(execSyncUncached, sessionAsyncUncached);
            AssertDeltaEntriesEqual(execSyncUncached, execSyncCached);
            AssertDeltaEntriesEqual(execSyncUncached, execAsyncCached);

            using var canceledCts = new CancellationTokenSource();
            canceledCts.Cancel();

            Assert.Throws<OperationCanceledException>((Action)(() =>
                ArchiveComparerExecutor.ExecuteComparison(srcInput, dstInput, canceledCts.Token)));
            Assert.Throws<OperationCanceledException>((Action)(() =>
                ArchiveComparerExecutor.ExecuteSaveDelta(null, null, srcInput, dstInput, (_, _) => { }, canceledCts.Token)));
            await Assert.ThrowsAsync<OperationCanceledException>(() =>
                ArchiveComparerExecutor.ExecuteSaveDeltaAsync(null, null, srcInput, dstInput, (_, _) => Task.CompletedTask, canceledCts.Token));
            Assert.Throws<OperationCanceledException>((Action)(() =>
                ArchiveComparerSession.ExecuteSaveDelta(null, null, srcInput, dstInput, (_, _) => { }, canceledCts.Token)));
            await Assert.ThrowsAsync<OperationCanceledException>(() =>
                ArchiveComparerSession.ExecuteSaveDeltaAsync(null, null, srcInput, dstInput, (_, _) => Task.CompletedTask, canceledCts.Token));
        }
        finally
        {
            source.Dispose();
            destination.Dispose();
        }
    }

    private sealed class CancelAfterEnumerationList<T> : IReadOnlyList<T>
    {
        private readonly IReadOnlyList<T> inner;
        private readonly Action onEnumerationComplete;

        public CancelAfterEnumerationList(IReadOnlyList<T> inner, Action onEnumerationComplete)
        {
            this.inner = inner;
            this.onEnumerationComplete = onEnumerationComplete;
        }

        public T this[int index] => inner[index];
        public int Count => inner.Count;

        public IEnumerator<T> GetEnumerator()
        {
            for (int i = 0; i < inner.Count; i++)
                yield return inner[i];
            onEnumerationComplete?.Invoke();
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class CancelingAsset : AssetGeneric
    {
        private readonly Action onSerialize;

        public CancelingAsset(string assetName, AssetType assetType, byte[] data, Action onSerialize)
            : base(assetName, assetType, data)
        {
            this.onSerialize = onSerialize;
        }

        public override void Serialize(EvilHop.Primitives.EndianWriter writer)
        {
            onSerialize?.Invoke();
            base.Serialize(writer);
        }
    }

    [Fact]
    public void ArchiveComparer_CompareArchivesAndCompareSnapshots_PreserveExactInsertionOrderingAndBuildReportParity()
    {
        var source = CreateTestArchive();
        var destination = CreateTestArchive();

        try
        {
            // Intentionally non-sorted, interleaved IDs across all four comparison buckets.
            source.AddNewAsset(new AssetGeneric("SRC_ONLY_B", AssetType.Texture, [1, 2]) { assetID = 0x90000005u }, 0);
            source.AddNewAsset(new AssetGeneric("MOD_B", AssetType.Model, [10, 20]) { assetID = 0x90000009u }, 0);
            source.AddNewAsset(new AssetGeneric("SAME_B", AssetType.SimpleObject, [30, 40]) { assetID = 0x90000007u }, 0);
            source.AddNewAsset(new AssetGeneric("SRC_ONLY_A", AssetType.Trigger, [3, 4]) { assetID = 0x90000001u }, 0);
            source.AddNewAsset(new AssetGeneric("SAME_C", AssetType.Texture, [50]) { assetID = 0x9000000Au }, 0);
            source.AddNewAsset(new AssetGeneric("MOD_C", AssetType.Model, [60]) { assetID = 0x9000000Bu }, 0);
            source.AddNewAsset(new AssetGeneric("MOD_A", AssetType.RawImage, [70, 71]) { assetID = 0x90000002u }, 0);
            source.AddNewAsset(new AssetGeneric("SAME_A", AssetType.RawImage, [80, 81]) { assetID = 0x90000003u }, 0);

            destination.AddNewAsset(new AssetGeneric("DST_ONLY_B", AssetType.Texture, [9, 8]) { assetID = 0x90000008u }, 0);
            destination.AddNewAsset(new AssetGeneric("SAME_A", AssetType.RawImage, [80, 81]) { assetID = 0x90000003u }, 0);
            destination.AddNewAsset(new AssetGeneric("MOD_A", AssetType.RawImage, [70, 99]) { assetID = 0x90000002u }, 0);
            destination.AddNewAsset(new AssetGeneric("DST_ONLY_A", AssetType.Model, [7, 6]) { assetID = 0x90000004u }, 0);
            destination.AddNewAsset(new AssetGeneric("MOD_C", AssetType.Model, [61]) { assetID = 0x9000000Bu }, 0);
            destination.AddNewAsset(new AssetGeneric("SAME_C", AssetType.Texture, [50]) { assetID = 0x9000000Au }, 0);
            destination.AddNewAsset(new AssetGeneric("SAME_B", AssetType.SimpleObject, [30, 40]) { assetID = 0x90000007u }, 0);
            destination.AddNewAsset(new AssetGeneric("MOD_B", AssetType.Model, [10, 21]) { assetID = 0x90000009u }, 0);
            destination.AddNewAsset(new AssetGeneric("DST_ONLY_C", AssetType.Trigger, [5]) { assetID = 0x90000006u }, 0);

            ArchiveComparisonSnapshot srcSnapshot = ArchiveComparisonSnapshot.Capture(source);
            ArchiveComparisonSnapshot dstSnapshot = ArchiveComparisonSnapshot.Capture(destination);

            ArchiveComparisonResult archiveResult = ArchiveComparer.CompareArchives(source, destination);
            ArchiveComparisonResult snapshotResult = ArchiveComparer.CompareSnapshots(srcSnapshot, dstSnapshot);

            static ArchiveAssetKey[] HostKeys(IReadOnlyList<ArchiveAssetComparison> list, bool useDest) =>
                list.Select(c =>
                {
                    var host = useDest ? c.DestinationHost : c.SourceHost;
                    return new ArchiveAssetKey(host.AssetID, host.AssetType);
                }).ToArray();

            static ArchiveAssetKey[] RecordKeys(IReadOnlyList<ArchiveAssetComparison> list, bool useDest) =>
                list.Select(c =>
                {
                    var record = useDest ? c.DestinationRecord : c.SourceRecord;
                    return new ArchiveAssetKey(record.AssetID, record.AssetType);
                }).ToArray();

            ArchiveAssetKey[] expectedSourceOnly =
            [
                new(0x90000005u, AssetType.Texture),
                new(0x90000001u, AssetType.Trigger),
            ];
            ArchiveAssetKey[] expectedDestOnly =
            [
                new(0x90000008u, AssetType.Texture),
                new(0x90000004u, AssetType.Model),
                new(0x90000006u, AssetType.Trigger),
            ];
            ArchiveAssetKey[] expectedIdentical =
            [
                new(0x90000007u, AssetType.SimpleObject),
                new(0x9000000Au, AssetType.Texture),
                new(0x90000003u, AssetType.RawImage),
            ];
            ArchiveAssetKey[] expectedModified =
            [
                new(0x90000009u, AssetType.Model),
                new(0x9000000Bu, AssetType.Model),
                new(0x90000002u, AssetType.RawImage),
            ];

            Assert.Equal(expectedSourceOnly, HostKeys(archiveResult.AssetsOnlyInSource, useDest: false));
            Assert.Equal(expectedDestOnly, HostKeys(archiveResult.AssetsOnlyInDestination, useDest: true));
            Assert.Equal(expectedIdentical, HostKeys(archiveResult.IdenticalAssets, useDest: false));
            Assert.Equal(expectedModified, HostKeys(archiveResult.ModifiedAssets, useDest: false));

            Assert.Equal(expectedSourceOnly, RecordKeys(snapshotResult.AssetsOnlyInSource, useDest: false));
            Assert.Equal(expectedDestOnly, RecordKeys(snapshotResult.AssetsOnlyInDestination, useDest: true));
            Assert.Equal(expectedIdentical, RecordKeys(snapshotResult.IdenticalAssets, useDest: false));
            Assert.Equal(expectedModified, RecordKeys(snapshotResult.ModifiedAssets, useDest: false));

            string archiveReport = ArchiveComparerCoordinator.BuildReport(archiveResult);
            string snapshotReport = ArchiveComparerCoordinator.BuildReport(snapshotResult);
            Assert.Equal(archiveReport, snapshotReport);

            string nl = Environment.NewLine;
            string expectedReport =
                $"Assets present in source but not destination (2){nl}" +
                $"------------------------------------------------{nl}" +
                $"90000005 [Texture] SRC_ONLY_B{nl}" +
                $"90000001 [Trigger] SRC_ONLY_A{nl}" +
                $"{nl}" +
                $"Assets present in destination but not source (3){nl}" +
                $"------------------------------------------------{nl}" +
                $"90000008 [Texture] DST_ONLY_B{nl}" +
                $"90000004 [Model] DST_ONLY_A{nl}" +
                $"90000006 [Trigger] DST_ONLY_C{nl}" +
                $"{nl}" +
                $"Assets present in both with modified data (3){nl}" +
                $"---------------------------------------------{nl}" +
                $"90000009 [Model] MOD_B{nl}" +
                $"9000000B [Model] MOD_C{nl}" +
                $"90000002 [RawImage] MOD_A{nl}" +
                $"{nl}" +
                $"Assets present in both with identical data (3){nl}" +
                $"----------------------------------------------{nl}" +
                $"90000007 [SimpleObject] SAME_B{nl}" +
                $"9000000A [Texture] SAME_C{nl}" +
                $"90000003 [RawImage] SAME_A{nl}" +
                $"{nl}";

            Assert.Equal(expectedReport, archiveReport);
        }
        finally
        {
            source.Dispose();
            destination.Dispose();
        }
    }

    [Fact]
    public void ArchiveComparer_HonorsCancellationBeforeAndDuringPass1AndPass2()
    {
        // 1. Pre-canceled token on both CompareArchives and CompareSnapshots.
        (Archive preSource, Archive preDestination) = CreateComparisonArchivePair();
        try
        {
            using var preCanceled = new CancellationTokenSource();
            preCanceled.Cancel();

            Assert.Throws<OperationCanceledException>(() =>
                new ArchiveComparer(preSource, preDestination).CompareCancellable(preCanceled.Token));

            var srcSnap = ArchiveComparisonSnapshot.Capture(preSource);
            var dstSnap = ArchiveComparisonSnapshot.Capture(preDestination);
            Assert.Throws<OperationCanceledException>(() =>
                ArchiveComparer.CompareSnapshotsCancellable(srcSnap, dstSnap, preCanceled.Token));
        }
        finally
        {
            preSource.Dispose();
            preDestination.Dispose();
        }

        // 2. Snapshot pass 1 cancellation (canceled right after ToDictionary completes, before pass 1 loop).
        using (var pass1Cts = new CancellationTokenSource())
        {
            var srcRecords = new[]
            {
                new AssetRecord { AssetID = 0x81000001u, AssetType = AssetType.RawImage, AssetName = "S1", Data = [1] },
            };
            var dstRecords = new CancelAfterEnumerationList<AssetRecord>(
                [new AssetRecord { AssetID = 0x81000002u, AssetType = AssetType.RawImage, AssetName = "D1", Data = [2] }],
                () => pass1Cts.Cancel());

            var srcSnap = new ArchiveComparisonSnapshot(GameVersion.BFBB, Platform.GameCube, DateTime.UnixEpoch, "", null, srcRecords);
            var dstSnap = new ArchiveComparisonSnapshot(GameVersion.BFBB, Platform.GameCube, DateTime.UnixEpoch, "", null, dstRecords);

            Assert.Throws<OperationCanceledException>(() =>
                ArchiveComparer.CompareSnapshotsCancellable(srcSnap, dstSnap, pass1Cts.Token));
        }

        // 3. Snapshot pass 2 cancellation (source empty so pass 1 executes 0 iterations; pass 2 throws).
        using (var pass2Cts = new CancellationTokenSource())
        {
            var dstRecords = new CancelAfterEnumerationList<AssetRecord>(
                [new AssetRecord { AssetID = 0x82000001u, AssetType = AssetType.RawImage, AssetName = "D1", Data = [2] }],
                () => pass2Cts.Cancel());

            var srcSnap = new ArchiveComparisonSnapshot(GameVersion.BFBB, Platform.GameCube, DateTime.UnixEpoch, "", null, []);
            var dstSnap = new ArchiveComparisonSnapshot(GameVersion.BFBB, Platform.GameCube, DateTime.UnixEpoch, "", null, dstRecords);

            Assert.Throws<OperationCanceledException>(() =>
                ArchiveComparer.CompareSnapshotsCancellable(srcSnap, dstSnap, pass2Cts.Token));
        }

        // 4. Live Archive pass 1 cancellation (first source host cancels during serialization; second host is never serialized).
        using (var archivePass1Cts = new CancellationTokenSource())
        {
            var src = CreateTestArchive();
            var dst = CreateTestArchive();
            int secondAssetSerializeCalls = 0;
            try
            {
                src.AddNewAsset(new CancelingAsset("A1", AssetType.Texture, [1], () => archivePass1Cts.Cancel()) { assetID = 0x83000001u }, 0);
                src.AddNewAsset(new CancelingAsset("A2", AssetType.Texture, [2], () => secondAssetSerializeCalls++) { assetID = 0x83000002u }, 0);

                Assert.Throws<OperationCanceledException>(() =>
                    new ArchiveComparer(src, dst).CompareCancellable(archivePass1Cts.Token));
                Assert.Equal(0, secondAssetSerializeCalls);
            }
            finally
            {
                src.Dispose();
                dst.Dispose();
            }
        }

        // 5. Live Archive pass 2 cancellation (single source host cancels during pass 1; pass 2 throws before serializing destination-only host).
        using (var archivePass2Cts = new CancellationTokenSource())
        {
            var src = CreateTestArchive();
            var dst = CreateTestArchive();
            int dstOnlySerializeCalls = 0;
            try
            {
                src.AddNewAsset(new CancelingAsset("S1", AssetType.Texture, [1], () => archivePass2Cts.Cancel()) { assetID = 0x84000001u }, 0);
                dst.AddNewAsset(new CancelingAsset("D1", AssetType.Texture, [2], () => dstOnlySerializeCalls++) { assetID = 0x84000002u }, 0);

                Assert.Throws<OperationCanceledException>(() =>
                    new ArchiveComparer(src, dst).CompareCancellable(archivePass2Cts.Token));
                Assert.Equal(0, dstOnlySerializeCalls);
            }
            finally
            {
                src.Dispose();
                dst.Dispose();
            }
        }
    }

    [Fact]
    public void ArchiveComparer_CompareSnapshots_CoalescesNullDataToEmptyArrays()
    {
        var srcRecords = new[]
        {
            new AssetRecord { AssetID = 0x85000001u, AssetType = AssetType.RawImage, AssetName = "SRC_NULL_ONLY", Data = null },
            new AssetRecord { AssetID = 0x85000003u, AssetType = AssetType.RawImage, AssetName = "BOTH_NULL", Data = null },
            new AssetRecord { AssetID = 0x85000004u, AssetType = AssetType.RawImage, AssetName = "SRC_NULL_DST_EMPTY", Data = null },
            new AssetRecord { AssetID = 0x85000005u, AssetType = AssetType.RawImage, AssetName = "SRC_EMPTY_DST_NULL", Data = [] },
            new AssetRecord { AssetID = 0x85000006u, AssetType = AssetType.RawImage, AssetName = "SRC_NULL_DST_DATA", Data = null },
            new AssetRecord { AssetID = 0x85000007u, AssetType = AssetType.RawImage, AssetName = "SRC_DATA_DST_NULL", Data = [42] },
        };

        var dstRecords = new[]
        {
            new AssetRecord { AssetID = 0x85000002u, AssetType = AssetType.RawImage, AssetName = "DST_NULL_ONLY", Data = null },
            new AssetRecord { AssetID = 0x85000003u, AssetType = AssetType.RawImage, AssetName = "BOTH_NULL", Data = null },
            new AssetRecord { AssetID = 0x85000004u, AssetType = AssetType.RawImage, AssetName = "SRC_NULL_DST_EMPTY", Data = [] },
            new AssetRecord { AssetID = 0x85000005u, AssetType = AssetType.RawImage, AssetName = "SRC_EMPTY_DST_NULL", Data = null },
            new AssetRecord { AssetID = 0x85000006u, AssetType = AssetType.RawImage, AssetName = "SRC_NULL_DST_DATA", Data = [99] },
            new AssetRecord { AssetID = 0x85000007u, AssetType = AssetType.RawImage, AssetName = "SRC_DATA_DST_NULL", Data = null },
        };

        var srcSnap = new ArchiveComparisonSnapshot(GameVersion.BFBB, Platform.GameCube, DateTime.UnixEpoch, "", null, srcRecords);
        var dstSnap = new ArchiveComparisonSnapshot(GameVersion.BFBB, Platform.GameCube, DateTime.UnixEpoch, "", null, dstRecords);

        ArchiveComparisonResult result = ArchiveComparer.CompareSnapshots(srcSnap, dstSnap);

        var srcOnly = Assert.Single(result.AssetsOnlyInSource);
        Assert.Equal(0x85000001u, srcOnly.SourceRecord.AssetID);
        Assert.NotNull(srcOnly.SourceData);
        Assert.Empty(srcOnly.SourceData);
        Assert.Null(srcOnly.DestinationData);

        var dstOnly = Assert.Single(result.AssetsOnlyInDestination);
        Assert.Equal(0x85000002u, dstOnly.DestinationRecord.AssetID);
        Assert.Null(dstOnly.SourceData);
        Assert.NotNull(dstOnly.DestinationData);
        Assert.Empty(dstOnly.DestinationData);

        Assert.Equal(
            [0x85000003u, 0x85000004u, 0x85000005u],
            result.IdenticalAssets.Select(c => c.SourceRecord.AssetID).ToArray());
        foreach (var entry in result.IdenticalAssets)
        {
            Assert.NotNull(entry.SourceData);
            Assert.Empty(entry.SourceData);
            Assert.NotNull(entry.DestinationData);
            Assert.Empty(entry.DestinationData);
        }

        Assert.Equal(
            [0x85000006u, 0x85000007u],
            result.ModifiedAssets.Select(c => c.SourceRecord.AssetID).ToArray());
        Assert.NotNull(result.ModifiedAssets[0].SourceData);
        Assert.Empty(result.ModifiedAssets[0].SourceData);
        Assert.Equal([99], result.ModifiedAssets[0].DestinationData);
        Assert.Equal([42], result.ModifiedAssets[1].SourceData);
        Assert.NotNull(result.ModifiedAssets[1].DestinationData);
        Assert.Empty(result.ModifiedAssets[1].DestinationData);
    }

    [Fact]
    public void ArchiveComparer_CompareSnapshots_ThrowsArgumentExceptionOnDuplicateKeys()
    {
        var duplicateRecords = new[]
        {
            new AssetRecord { AssetID = 0x86000001u, AssetType = AssetType.Texture, AssetName = "DUP_1", Data = [1] },
            new AssetRecord { AssetID = 0x86000001u, AssetType = AssetType.Texture, AssetName = "DUP_2", Data = [2] },
        };
        var validRecords = new[]
        {
            new AssetRecord { AssetID = 0x86000001u, AssetType = AssetType.Texture, AssetName = "OK_TEX", Data = [1] },
            new AssetRecord { AssetID = 0x86000001u, AssetType = AssetType.Model, AssetName = "OK_MOD", Data = [1] },
        };

        var dupSnap = new ArchiveComparisonSnapshot(GameVersion.BFBB, Platform.GameCube, DateTime.UnixEpoch, "", null, duplicateRecords);
        var validSnap = new ArchiveComparisonSnapshot(GameVersion.BFBB, Platform.GameCube, DateTime.UnixEpoch, "", null, validRecords);

        Assert.Throws<ArgumentException>(() => ArchiveComparer.CompareSnapshots(dupSnap, validSnap));
        Assert.Throws<ArgumentException>(() => ArchiveComparer.CompareSnapshots(validSnap, dupSnap));

        // Same AssetID with distinct AssetTypes is valid and compares cleanly.
        ArchiveComparisonResult validResult = ArchiveComparer.CompareSnapshots(validSnap, validSnap);
        Assert.Equal(2, validResult.IdenticalAssets.Count);
        Assert.Empty(validResult.ModifiedAssets);
        Assert.Empty(validResult.AssetsOnlyInSource);
        Assert.Empty(validResult.AssetsOnlyInDestination);
    }

    [Fact]
    public void ArchiveComparer_CompareSnapshots_AvoidsKeyUnionDeduplicationAllocations()
    {
        const int identicalCount = 800;
        const int modifiedCount = 100;
        const int sourceOnlyCount = 50;
        const int destOnlyCount = 50;
        const int payloadSize = 64;

        var srcRecords = new List<AssetRecord>(identicalCount + modifiedCount + sourceOnlyCount);
        var dstRecords = new List<AssetRecord>(identicalCount + modifiedCount + destOnlyCount);
        uint nextId = 0x87000000u;

        for (int i = 0; i < identicalCount; i++)
        {
            uint id = nextId++;
            byte[] payload = new byte[payloadSize];
            payload[0] = (byte)(i & 0xFF);
            payload[^1] = (byte)((i >> 8) & 0xFF);
            srcRecords.Add(new AssetRecord { AssetID = id, AssetType = AssetType.RawImage, AssetName = $"SAME_{i}", Data = payload });
            dstRecords.Add(new AssetRecord { AssetID = id, AssetType = AssetType.RawImage, AssetName = $"SAME_{i}", Data = (byte[])payload.Clone() });
        }

        for (int i = 0; i < modifiedCount; i++)
        {
            uint id = nextId++;
            byte[] srcData = new byte[payloadSize];
            byte[] dstData = new byte[payloadSize];
            srcData[0] = (byte)i;
            dstData[0] = (byte)i;
            dstData[^1] = 0xFF;
            srcRecords.Add(new AssetRecord { AssetID = id, AssetType = AssetType.RawImage, AssetName = $"MOD_{i}", Data = srcData });
            dstRecords.Add(new AssetRecord { AssetID = id, AssetType = AssetType.RawImage, AssetName = $"MOD_{i}", Data = dstData });
        }

        for (int i = 0; i < sourceOnlyCount; i++)
        {
            uint id = nextId++;
            srcRecords.Add(new AssetRecord { AssetID = id, AssetType = AssetType.RawImage, AssetName = $"SRC_{i}", Data = new byte[payloadSize] });
        }

        for (int i = 0; i < destOnlyCount; i++)
        {
            uint id = nextId++;
            dstRecords.Add(new AssetRecord { AssetID = id, AssetType = AssetType.RawImage, AssetName = $"DST_{i}", Data = new byte[payloadSize] });
        }

        var srcSnap = new ArchiveComparisonSnapshot(GameVersion.BFBB, Platform.GameCube, DateTime.UnixEpoch, "", null, srcRecords);
        var dstSnap = new ArchiveComparisonSnapshot(GameVersion.BFBB, Platform.GameCube, DateTime.UnixEpoch, "", null, dstRecords);

        // Warm up JIT/caches so only steady-state comparison allocations are measured.
        for (int i = 0; i < 3; i++)
            _ = ArchiveComparer.CompareSnapshots(srcSnap, dstSnap);

        long before = GC.GetAllocatedBytesForCurrentThread();
        ArchiveComparisonResult result = ArchiveComparer.CompareSnapshots(srcSnap, dstSnap);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(identicalCount, result.IdenticalAssets.Count);
        Assert.Equal(modifiedCount, result.ModifiedAssets.Count);
        Assert.Equal(sourceOnlyCount, result.AssetsOnlyInSource.Count);
        Assert.Equal(destOnlyCount, result.AssetsOnlyInDestination.Count);

        // Previous Concat().Distinct() implementation allocated ~236,504 B on this 1,000-asset dataset
        // (including ~73 KiB for the temporary deduplication Set<ArchiveAssetKey> and LINQ iterators).
        // Two-pass dictionary iteration allocates ~163,216 B.
        Assert.True(
            allocated < 200_000,
            $"Expected two-pass CompareSnapshots to allocate < 200,000 B without Concat().Distinct() set overhead, but allocated {allocated:N0} B.");
    }
}
