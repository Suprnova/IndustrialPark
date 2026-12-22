using EvilHop.Assets;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using System;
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

        var legacySrcOnly = new AssetTIMR("LEGACY_SRC_ONLY") { assetID = 0x02000001u, Time = 1.0f };
        legacySrcOnly.SetGame(GameVersion.BFBB);
        var legacyDstOnly = new AssetTIMR("LEGACY_DST_ONLY") { assetID = 0x02000002u, Time = 2.0f };
        legacyDstOnly.SetGame(GameVersion.BFBB);
        var legacyModSrc = new AssetTIMR("LEGACY_MOD") { assetID = 0x02000003u, Time = 1.0f };
        legacyModSrc.SetGame(GameVersion.BFBB);
        var legacyModDst = new AssetTIMR("LEGACY_MOD") { assetID = 0x02000003u, Time = 4.0f };
        legacyModDst.SetGame(GameVersion.BFBB);
        var legacySameSrc = new AssetTIMR("LEGACY_SAME") { assetID = 0x02000004u, Time = 5.0f };
        legacySameSrc.SetGame(GameVersion.BFBB);
        var legacySameDst = new AssetTIMR("LEGACY_SAME") { assetID = 0x02000004u, Time = 5.0f };
        legacySameDst.SetGame(GameVersion.BFBB);

        source.AddNewAssetHost(AssetHost.FromEvilHop(evilSrcOnly, GameVersion.BFBB, Platform.GameCube), srcLayer);
        source.AddNewAssetHost(AssetHost.FromEvilHop(evilModSrc, GameVersion.BFBB, Platform.GameCube), srcLayer);
        source.AddNewAssetHost(AssetHost.FromEvilHop(evilSameSrc, GameVersion.BFBB, Platform.GameCube), srcLayer);
        source.AddNewAsset(legacySrcOnly, srcLayer);
        source.AddNewAsset(legacyModSrc, srcLayer);
        source.AddNewAsset(legacySameSrc, srcLayer);

        destination.AddNewAssetHost(AssetHost.FromEvilHop(evilDstOnly, GameVersion.BFBB, Platform.GameCube), dstLayer);
        destination.AddNewAssetHost(AssetHost.FromEvilHop(evilModDst, GameVersion.BFBB, Platform.GameCube), dstLayer);
        destination.AddNewAssetHost(AssetHost.FromEvilHop(evilSameDst, GameVersion.BFBB, Platform.GameCube), dstLayer);
        destination.AddNewAsset(legacyDstOnly, dstLayer);
        destination.AddNewAsset(legacyModDst, dstLayer);
        destination.AddNewAsset(legacySameDst, dstLayer);

        ArchiveComparisonResult comparison = ArchiveComparer.CompareArchives(source, destination);
        string report = ArchiveComparerCoordinator.BuildReport(comparison);

        Assert.Contains("Assets present in source but not destination (2)", report);
        Assert.Contains("01000001 [CameraCurve] EVIL_SRC_ONLY", report);
        Assert.Contains("02000001 [Timer] LEGACY_SRC_ONLY", report);

        Assert.Contains("Assets present in destination but not source (2)", report);
        Assert.Contains("01000002 [CameraCurve] EVIL_DST_ONLY", report);
        Assert.Contains("02000002 [Timer] LEGACY_DST_ONLY", report);

        Assert.Contains("Assets present in both with modified data (2)", report);
        Assert.Contains("01000003 [CameraCurve] EVIL_MOD", report);
        Assert.Contains("02000003 [Timer] LEGACY_MOD", report);

        Assert.Contains("Assets present in both with identical data (2)", report);
        Assert.Contains("01000004 [CameraCurve] EVIL_SAME", report);
        Assert.Contains("02000004 [Timer] LEGACY_SAME", report);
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
}
