using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Other.Async;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using IndustrialPark.AssetEditors;

namespace IndustrialParkTest.AssetEditors;

public class SoundEditorCoordinatorTests
{
    [Theory]
    [InlineData(GameVersion.BFBB, Platform.Xbox, AssetType.Sound, true, false, true)]
    [InlineData(GameVersion.BFBB, Platform.GameCube, AssetType.StreamingSound, false, false, false)]
    [InlineData(GameVersion.Incredibles, Platform.GameCube, AssetType.StreamingSound, true, false, true)]
    [InlineData(GameVersion.Incredibles, Platform.GameCube, AssetType.Sound, false, false, true)]
    [InlineData(GameVersion.BFBB, Platform.PlayStation2, AssetType.Sound, false, true, false)]
    [InlineData(GameVersion.BFBB, Platform.PlayStation2, AssetType.StreamingSound, false, false, false)]
    public void GetCapabilities_ComputesPlatformAndGameRules(
        GameVersion game,
        Platform platform,
        AssetType assetType,
        bool expectedCompress,
        bool expectedPs2Loop,
        bool expectedForceMono)
    {
        var capabilities = SoundEditorCoordinator.GetCapabilities(game, platform, assetType);
        Assert.Equal(expectedCompress, capabilities.CompressEnabled);
        Assert.Equal(expectedPs2Loop, capabilities.Ps2LoopingEnabled);
        Assert.Equal(expectedForceMono, capabilities.ForceMonoEnabled);
    }

    [Theory]
    [InlineData(GameVersion.BFBB, Platform.GameCube, ".DSP")]
    [InlineData(GameVersion.Incredibles, Platform.GameCube, "")]
    [InlineData(GameVersion.BFBB, Platform.Xbox, ".WAV")]
    [InlineData(GameVersion.BFBB, Platform.PlayStation2, ".VAG")]
    public void GetRawExportExtension_ReturnsExpectedExtension(GameVersion game, Platform platform, string expected)
    {
        Assert.Equal(expected, SoundEditorCoordinator.GetRawExportExtension(game, platform));
    }

    [Fact]
    public void ResolveImportSampleRate_ReturnsZeroWhenUncheckedAndRateWhenChecked()
    {
        Assert.Equal(0, SoundEditorCoordinator.ResolveImportSampleRate(false, 44100m));
        Assert.Equal(32000, SoundEditorCoordinator.ResolveImportSampleRate(true, 32000m));
    }

    [Fact]
    public void TryCalculateDuration_HandlesValidAndInvalidInputs()
    {
        Assert.Equal(TimeSpan.FromSeconds(2.5), SoundEditorCoordinator.TryCalculateDuration(100000, 40000));
        Assert.Null(SoundEditorCoordinator.TryCalculateDuration(100, 0));
        Assert.Null(SoundEditorCoordinator.TryCalculateDuration(-1, 44100));
        Assert.Null(SoundEditorCoordinator.TryCalculateDuration(double.NaN, 44100));
        Assert.Null(SoundEditorCoordinator.TryCalculateDuration(100, double.PositiveInfinity));
    }

    [Fact]
    public void FormatSoundLength_FormatsDurationOrUnknown()
    {
        Assert.Equal("Length: Unknown", SoundEditorCoordinator.FormatSoundLength(null));
        Assert.Equal("Length: 01:05.250", SoundEditorCoordinator.FormatSoundLength(TimeSpan.FromMilliseconds(65250)));
    }

    [Fact]
    public void TrySnapshotRawSoundData_ReturnsTrueWithBytes_AndCapturesErrorOnException()
    {
        byte[] expected = [0x10, 0x20, 0x30, 0x40];
        bool ok = SoundEditorCoordinator.TrySnapshotRawSoundData(() => expected, out byte[] actual, out Exception error);
        Assert.True(ok);
        Assert.Same(expected, actual);
        Assert.Null(error);

        bool failed = SoundEditorCoordinator.TrySnapshotRawSoundData(
            () => throw new InvalidOperationException("snapshot failed"),
            out byte[] failedBytes,
            out Exception failedError);
        Assert.False(failed);
        Assert.Null(failedBytes);
        var invalidOp = Assert.IsType<InvalidOperationException>(failedError);
        Assert.Equal("snapshot failed", invalidOp.Message);
    }

    [Fact]
    public async Task ExportRawSoundAsync_SnapshotsSynchronouslyOnCallerThreadBeforeAsyncWrite()
    {
        int callerThreadId = Environment.CurrentManagedThreadId;
        int snapshotThreadId = -1;
        int snapshotCallCount = 0;
        bool snapshotCompletedBeforeWriteStarted = false;
        Exception capturedError = null;
        byte[] expectedBytes = [1, 2, 3, 4, 5, 6, 7, 8];

        string tempFile = Path.Combine(Path.GetTempPath(), $"ip_raw_sound_export_{Guid.NewGuid():N}.bin");
        try
        {
            var ct = TestContext.Current.CancellationToken;
            bool exported = await SoundEditorCoordinator.ExportRawSoundAsync(
                () =>
                {
                    snapshotCallCount++;
                    snapshotThreadId = Environment.CurrentManagedThreadId;
                    return expectedBytes;
                },
                async (bytes, token) =>
                {
                    snapshotCompletedBeforeWriteStarted = snapshotCallCount == 1;
                    await Task.Run(async () =>
                    {
                        await File.WriteAllBytesAsync(tempFile, bytes, token).ConfigureAwait(false);
                    }, token).ConfigureAwait(false);
                },
                onError: ex => capturedError = ex,
                cancellationToken: ct);

            Assert.True(exported);
            Assert.Null(capturedError);
            Assert.Equal(1, snapshotCallCount);
            Assert.Equal(callerThreadId, snapshotThreadId);
            Assert.True(snapshotCompletedBeforeWriteStarted);
            Assert.Equal(expectedBytes, await File.ReadAllBytesAsync(tempFile, ct));
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }

    [Fact]
    public async Task ExportRawSoundAsync_WhenSnapshotThrows_InvokesOnErrorAndSkipsAsyncWrite()
    {
        bool writeCalled = false;
        Exception capturedError = null;

        bool exported = await SoundEditorCoordinator.ExportRawSoundAsync(
            () => throw new InvalidOperationException("SNDI entry missing"),
            (_, _) =>
            {
                writeCalled = true;
                return Task.CompletedTask;
            },
            onError: ex => capturedError = ex,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(exported);
        Assert.False(writeCalled);
        var invalidOp = Assert.IsType<InvalidOperationException>(capturedError);
        Assert.Equal("SNDI entry missing", invalidOp.Message);
    }

    [Fact]
    public async Task ReadSoundFileBytesAsync_UsesInjectedReader_ValidatesPath_AndHonorsCancellation()
    {
        var ct = TestContext.Current.CancellationToken;
        byte[] expected = [0xDE, 0xAD, 0xBE, 0xEF];
        string requestedPath = null;

        byte[] actual = await SoundEditorCoordinator.ReadSoundFileBytesAsync(
            "voice.vag",
            ct,
            (path, _) =>
            {
                requestedPath = path;
                return Task.FromResult(expected);
            });

        Assert.Equal("voice.vag", requestedPath);
        Assert.Same(expected, actual);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            SoundEditorCoordinator.ReadSoundFileBytesAsync("   ", ct));

        bool readerCalled = false;
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            SoundEditorCoordinator.ReadSoundFileBytesAsync(
                "voice.vag",
                cts.Token,
                (_, _) =>
                {
                    readerCalled = true;
                    return Task.FromResult(expected);
                }));
        Assert.False(readerCalled);

        await Assert.ThrowsAsync<IOException>(() =>
            SoundEditorCoordinator.ReadSoundFileBytesAsync(
                "locked.jaw",
                ct,
                (_, _) => Task.FromException<byte[]>(new IOException("File is locked"))));
    }

    [Fact]
    public async Task ReadSoundFileBytesAsync_ReadsFileFromDiskWhenNoDelegateProvided()
    {
        var ct = TestContext.Current.CancellationToken;
        byte[] expected = [0x11, 0x22, 0x33, 0x44, 0x55];
        string tempFile = Path.Combine(Path.GetTempPath(), $"ip_sound_read_{Guid.NewGuid():N}.bin");

        try
        {
            await File.WriteAllBytesAsync(tempFile, expected, ct);
            byte[] actual = await SoundEditorCoordinator.ReadSoundFileBytesAsync(tempFile, ct);
            Assert.Equal(expected, actual);
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }

    [Fact]
    public async Task ReadSoundFileBytesAsync_WithProgressCoordinator_RejectsReentrantCallAndRoutesErrors()
    {
        var ct = TestContext.Current.CancellationToken;
        using var coordinator = new AsyncProgressCoordinator();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        byte[] appliedBytes = null;

        Task<AsyncProgressResult<byte[]>> firstRun = coordinator.RunAsync(
            "Importing Raw Audio",
            (_, token) => SoundEditorCoordinator.ReadSoundFileBytesAsync(
                "raw.dsp",
                token,
                async (_, _) =>
                {
                    entered.TrySetResult();
                    await release.Task.ConfigureAwait(false);
                    return [0x01, 0x02];
                }),
            cancellationToken: ct,
            onSuccess: bytes => appliedBytes = bytes);

        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        Assert.True(coordinator.IsRunning);

        // Concurrent call while busy must be rejected without executing
        bool secondWorkCalled = false;
        AsyncProgressResult<byte[]> secondResult = await coordinator.RunAsync(
            "Importing JAW Data",
            (_, token) => SoundEditorCoordinator.ReadSoundFileBytesAsync(
                "clip.jaw",
                token,
                (_, _) =>
                {
                    secondWorkCalled = true;
                    return Task.FromResult(new byte[] { 0x09 });
                }),
            cancellationToken: ct);

        Assert.False(secondResult.Executed);
        Assert.False(secondWorkCalled);

        release.TrySetResult();
        AsyncProgressResult<byte[]> firstResult = await firstRun;
        Assert.True(firstResult.Succeeded);
        Assert.Equal(new byte[] { 0x01, 0x02 }, appliedBytes);
        Assert.False(coordinator.IsRunning);

        // I/O failure routes cleanly to onError without throwing out of RunAsync
        Exception capturedError = null;
        AsyncProgressResult<byte[]> failedResult = await coordinator.RunAsync(
            "Importing JAW Data",
            (_, token) => SoundEditorCoordinator.ReadSoundFileBytesAsync(
                "missing.jaw",
                token,
                (_, _) => Task.FromException<byte[]>(new IOException("Read failed"))),
            cancellationToken: ct,
            onError: ex => capturedError = ex);

        Assert.True(failedResult.Executed);
        Assert.False(failedResult.Succeeded);
        Assert.IsType<IOException>(capturedError);
    }

    [Fact]
    public void ResolveGameAndPlatform_UsesArchiveWhenPresent_AndFallsBackToAssetHostWhenNull()
    {
        var archive = new Archive(
            Platform.Xbox,
            GameVersion.Incredibles,
            DateTime.UnixEpoch,
            "SOUND_GUARD_TEST",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: HeadlessArchiveHost.Instance);

        var sound = new IndustrialPark.Assets.AssetSound(
            "fallback_sound",
            AssetType.Sound,
            GameVersion.BFBB,
            Platform.PlayStation2,
            [1, 2, 3, 4]);
        AssetHost fallbackHost = AssetHost.FromLegacy(sound, Platform.PlayStation2);

        Assert.Equal((GameVersion.Incredibles, Platform.Xbox), SoundEditorCoordinator.ResolveGameAndPlatform(archive, fallbackHost));
        Assert.Equal((GameVersion.BFBB, Platform.PlayStation2), SoundEditorCoordinator.ResolveGameAndPlatform(null, fallbackHost));
        Assert.Throws<ArgumentNullException>(() => SoundEditorCoordinator.ResolveGameAndPlatform(null, null));
    }

    [Fact]
    public void NullArchiveGuards_SkipOrReportCleanlyWithoutNullReferenceException()
    {
        var sound = new IndustrialPark.Assets.AssetSound(
            "detached_sound",
            AssetType.Sound,
            GameVersion.BFBB,
            Platform.Xbox,
            [1, 2, 3, 4]);

        Assert.Null(SoundEditorCoordinator.TryGetSndiHost(null));

        var ex = Assert.Throws<InvalidOperationException>(() =>
            SoundEditorCoordinator.GetRequiredSoundData(null, sound.assetID, sound.Data));
        Assert.Contains("Archive", ex.Message, StringComparison.OrdinalIgnoreCase);

        bool snapshotOk = SoundEditorCoordinator.TrySnapshotRawSoundData(
            () => SoundEditorCoordinator.GetRequiredSoundData(null, sound.assetID, sound.Data),
            out byte[] snapshotBytes,
            out Exception snapshotError);
        Assert.False(snapshotOk);
        Assert.Null(snapshotBytes);
        Assert.IsType<InvalidOperationException>(snapshotError);

        Assert.False(SoundEditorCoordinator.TryApplySoundInfoEdit(null, sound, new object()));
        Assert.False(SoundEditorCoordinator.TryApplyJawData(null, sound, [0x10, 0x20]));

        // With an archive present but no SNDI host, TryGetSndiHost returns null and TryApplySoundInfoEdit returns false.
        var archive = new Archive(
            Platform.Xbox,
            GameVersion.BFBB,
            DateTime.UnixEpoch,
            "SOUND_GUARD_NO_SNDI",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: HeadlessArchiveHost.Instance);
        archive.AddLayer(LayerType.Default);

        Assert.Null(SoundEditorCoordinator.TryGetSndiHost(archive));
        Assert.False(SoundEditorCoordinator.TryApplySoundInfoEdit(archive, sound, new object()));
        Assert.False(SoundEditorCoordinator.TryApplyJawData(archive, sound, null));
        Assert.True(SoundEditorCoordinator.TryApplyJawData(archive, sound, [0x01, 0x02, 0x03]));
    }

    [Fact]
    public void GetSoundActionState_TransitionsAllRunnerGatedActionsConsistently_WhileKeepingStopEnabled()
    {
        SoundEditorActionState disabled = SoundEditorCoordinator.GetSoundActionState(actionsEnabled: false);
        Assert.False(disabled.PlayEnabled);
        Assert.True(disabled.StopEnabled);
        Assert.False(disabled.ImportSoundEnabled);
        Assert.False(disabled.ImportRawEnabled);
        Assert.False(disabled.ExportRawEnabled);
        Assert.False(disabled.ExportEnabled);
        Assert.False(disabled.GenerateJawDataEnabled);
        Assert.False(disabled.ImportJawDataEnabled);

        SoundEditorActionState enabled = SoundEditorCoordinator.GetSoundActionState(actionsEnabled: true);
        Assert.True(enabled.PlayEnabled);
        Assert.True(enabled.StopEnabled);
        Assert.True(enabled.ImportSoundEnabled);
        Assert.True(enabled.ImportRawEnabled);
        Assert.True(enabled.ExportRawEnabled);
        Assert.True(enabled.ExportEnabled);
        Assert.True(enabled.GenerateJawDataEnabled);
        Assert.True(enabled.ImportJawDataEnabled);
    }

    [Theory]
    [InlineData(false, false, false, true)]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, false, true, false)]
    [InlineData(true, true, true, false)]
    public void CanBeginSoundImport_RejectsClosedDisposedOrRunningState(
        bool isClosed,
        bool isDisposed,
        bool isOperationRunning,
        bool expected)
    {
        Assert.Equal(expected, SoundEditorCoordinator.CanBeginSoundImport(isClosed, isDisposed, isOperationRunning));
    }

    [Fact]
    public void ImportLabelState_RestoresLabelsOnRejectedRun_AndSkipsWhenClosedOrDisposed()
    {
        SoundEditorImportLabelState inProgress = SoundEditorCoordinator.ResolveImportLabelState(
            SoundEditorImportLabelState.Idle,
            importCompleted: false,
            executed: false);
        Assert.Equal("Import in progress...", inProgress.StatusText);
        Assert.False(inProgress.SoundLengthVisible);
        Assert.False(inProgress.SoundSizeVisible);

        // Rejected run (Executed == false, onFinally skipped) must restore labels.
        Assert.True(SoundEditorCoordinator.ShouldRestoreImportLabels(
            isClosed: false,
            isDisposed: false,
            executed: false,
            onFinallyInvoked: false));
        SoundEditorImportLabelState restoredAfterReject = SoundEditorCoordinator.ResolveImportLabelState(
            inProgress,
            importCompleted: true,
            executed: false);
        Assert.Equal(SoundEditorImportLabelState.Idle, restoredAfterReject);
        Assert.Equal(string.Empty, restoredAfterReject.StatusText);
        Assert.True(restoredAfterReject.SoundLengthVisible);
        Assert.True(restoredAfterReject.SoundSizeVisible);

        // Normal run that already restored labels in onFinally does not need duplicate restoration.
        Assert.False(SoundEditorCoordinator.ShouldRestoreImportLabels(
            isClosed: false,
            isDisposed: false,
            executed: true,
            onFinallyInvoked: true));

        // Closed or disposed editor must skip touching controls.
        Assert.False(SoundEditorCoordinator.ShouldRestoreImportLabels(
            isClosed: true,
            isDisposed: false,
            executed: false,
            onFinallyInvoked: false));
        Assert.False(SoundEditorCoordinator.ShouldRestoreImportLabels(
            isClosed: false,
            isDisposed: true,
            executed: false,
            onFinallyInvoked: false));
        Assert.Equal(inProgress, SoundEditorCoordinator.ResolveImportLabelState(
            inProgress,
            importCompleted: true,
            executed: false,
            isClosed: true));
        Assert.Equal(inProgress, SoundEditorCoordinator.ResolveImportLabelState(
            inProgress,
            importCompleted: true,
            executed: false,
            isDisposed: true));
    }

    [Fact]
    public async Task SharedRunnerPlaybackAndRejectedImport_KeepActionFlagsAndImportLabelsSynchronized()
    {
        var ct = TestContext.Current.CancellationToken;
        using var runner = new AsyncOperationRunner();
        using var coordinator = new AsyncProgressCoordinator(sharedRunner: runner);

        var playbackStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releasePlayback = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        SoundEditorActionState actionState = SoundEditorCoordinator.GetSoundActionState(actionsEnabled: true);
        SoundEditorImportLabelState labelState = SoundEditorImportLabelState.Idle;

        // Simulate PlaySoundSnapshotAsync occupying the shared runner.
        actionState = SoundEditorCoordinator.GetSoundActionState(actionsEnabled: false);
        Task playbackTask = runner.RunAsync(async (_, token) =>
        {
            playbackStarted.TrySetResult();
            await releasePlayback.Task.WaitAsync(TimeSpan.FromSeconds(5), token).ConfigureAwait(false);
        }, cancellationToken: ct);

        await playbackStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

        Assert.True(coordinator.IsRunning);
        Assert.False(actionState.PlayEnabled);
        Assert.True(actionState.StopEnabled);
        Assert.False(actionState.ImportSoundEnabled);
        Assert.False(actionState.ImportRawEnabled);
        Assert.False(actionState.ExportRawEnabled);
        Assert.False(actionState.ExportEnabled);
        Assert.False(actionState.GenerateJawDataEnabled);
        Assert.False(actionState.ImportJawDataEnabled);

        // Pre-check rejects import before mutating labels while playback is active.
        Assert.False(SoundEditorCoordinator.CanBeginSoundImport(
            isClosed: false,
            isDisposed: false,
            isOperationRunning: coordinator.IsRunning));
        Assert.Equal(SoundEditorImportLabelState.Idle, labelState);

        // Even if a RunAsync call slips past the pre-check and is rejected by TryEnterGate (Executed == false),
        // onFinally is skipped by AsyncProgressCoordinator, and the fallback restores idle labels.
        labelState = SoundEditorImportLabelState.InProgress;
        bool onFinallyInvoked = false;
        AsyncProgressResult<byte[]> rejectedResult = await coordinator.RunAsync(
            "Importing Sound",
            (_, _) => Task.FromResult(new byte[] { 1, 2, 3 }),
            cancellationToken: ct,
            onFinally: () => onFinallyInvoked = true);

        Assert.False(rejectedResult.Executed);
        Assert.False(onFinallyInvoked);
        Assert.True(SoundEditorCoordinator.ShouldRestoreImportLabels(
            isClosed: false,
            isDisposed: false,
            executed: rejectedResult.Executed,
            onFinallyInvoked: onFinallyInvoked));

        labelState = SoundEditorCoordinator.ResolveImportLabelState(
            labelState,
            importCompleted: true,
            executed: rejectedResult.Executed);
        Assert.Equal(SoundEditorImportLabelState.Idle, labelState);

        // Complete playback and verify all runner-gated actions re-enable.
        releasePlayback.TrySetResult();
        await playbackTask;
        actionState = SoundEditorCoordinator.GetSoundActionState(actionsEnabled: true);

        Assert.False(coordinator.IsRunning);
        Assert.True(actionState.PlayEnabled);
        Assert.True(actionState.StopEnabled);
        Assert.True(actionState.ImportSoundEnabled);
        Assert.True(actionState.ImportRawEnabled);
        Assert.True(actionState.ExportRawEnabled);
        Assert.True(actionState.ExportEnabled);
        Assert.True(actionState.GenerateJawDataEnabled);
        Assert.True(actionState.ImportJawDataEnabled);
        Assert.True(SoundEditorCoordinator.CanBeginSoundImport(
            isClosed: false,
            isDisposed: false,
            isOperationRunning: coordinator.IsRunning));
    }

    [Theory]
    [InlineData(false, false, false, true)]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, false, true, false)]
    [InlineData(true, true, true, false)]
    public void CanBeginSoundPlayback_And_ShouldRestoreSoundActionsAfterPlayback_RejectClosedDisposedOrRunningState(
        bool isClosed,
        bool isDisposed,
        bool isOperationRunning,
        bool expected)
    {
        Assert.Equal(expected, SoundEditorCoordinator.CanBeginSoundPlayback(isClosed, isDisposed, isOperationRunning));
        Assert.Equal(expected, SoundEditorCoordinator.ShouldRestoreSoundActionsAfterPlayback(isClosed, isDisposed, isOperationRunning));
    }

    [Fact]
    public async Task PlaybackGuards_BlockStartAndActionRestoreWhileAsyncOperationRunnerIsBusy()
    {
        var ct = TestContext.Current.CancellationToken;
        using var runner = new AsyncOperationRunner();
        using var coordinator = new AsyncProgressCoordinator(sharedRunner: runner);

        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task activeWork = runner.RunAsync(async (_, token) =>
        {
            started.TrySetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(5), token).ConfigureAwait(false);
        }, cancellationToken: ct);

        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);

        Assert.True(runner.IsRunning);
        Assert.True(coordinator.IsRunning);
        Assert.False(SoundEditorCoordinator.CanBeginSoundPlayback(
            isClosed: false,
            isDisposed: false,
            isOperationRunning: runner.IsRunning || coordinator.IsRunning));
        Assert.False(SoundEditorCoordinator.ShouldRestoreSoundActionsAfterPlayback(
            isClosed: false,
            isDisposed: false,
            isOperationRunning: runner.IsRunning || coordinator.IsRunning));

        release.TrySetResult();
        await activeWork;

        Assert.False(runner.IsRunning);
        Assert.False(coordinator.IsRunning);
        Assert.True(SoundEditorCoordinator.CanBeginSoundPlayback(
            isClosed: false,
            isDisposed: false,
            isOperationRunning: runner.IsRunning || coordinator.IsRunning));
        Assert.True(SoundEditorCoordinator.ShouldRestoreSoundActionsAfterPlayback(
            isClosed: false,
            isDisposed: false,
            isOperationRunning: runner.IsRunning || coordinator.IsRunning));
    }
}
