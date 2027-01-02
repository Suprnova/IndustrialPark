using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using IndustrialPark.Undo;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xunit;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public sealed class EditorAsyncGenerationGuardTests
{
    private sealed class HeadlessNoOpProgressDialogFactory : IProgressDialogFactory
    {
        public static readonly HeadlessNoOpProgressDialogFactory Instance = new();
        public IProgressDialog Create(string title, bool cancellable) => null;
    }

    private sealed class GuardedTestEditor : InternalEditor
    {
        public readonly AsyncOperationRunner Runner = new();
        public readonly AsyncProgressCoordinator Coordinator;

        public GuardedTestEditor(Asset asset, ArchiveEditor archiveEditor) : base(asset, archiveEditor)
        {
            Coordinator = Lifecycle.Track(new AsyncProgressCoordinator(sharedRunner: Runner));
            Lifecycle.Track(Runner);
        }
    }

    [Fact]
    public void RunAssetGuardedAsync_SuppressesCallbacksOnAssetReplacement_AndAllowsOnFinallyOnOpenEditor()
    {
        RunOnSta(() =>
        {
            var ct = TestContext.Current.CancellationToken;
            var initialAsset = new AssetSIMP("guarded_simp", SharpDX.Vector3.Zero, AssetTemplate.Simple_Object);
            var replacement1 = new AssetSIMP("guarded_simp", SharpDX.Vector3.Zero, AssetTemplate.Simple_Object);
            var replacement2 = new AssetSIMP("guarded_simp", SharpDX.Vector3.Zero, AssetTemplate.Simple_Object);
            var replacement3 = new AssetSIMP("guarded_simp", SharpDX.Vector3.Zero, AssetTemplate.Simple_Object);

            using var archiveEditor = CreateArchiveEditor(Platform.GameCube, GameVersion.BFBB);
            using var editor = new GuardedTestEditor(initialAsset, archiveEditor);
            editor.Show();

            // 1. Generic overload: SetAsset runs before completion (work ignores cancellation).
            using (var started = new ManualResetEventSlim(false))
            {
                var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                bool progressCalled = false;
                bool successCalled = false;
                bool errorCalled = false;
                bool finallyCalled = false;

                var task = editor.RunAssetGuardedAsync(
                    editor.Coordinator,
                    "Stale Success",
                    async (progress, _) =>
                    {
                        started.Set();
                        await release.Task.WaitAsync(TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
                        progress?.Report(OperationProgress.Indeterminate("stale progress"));
                        return "stale-result";
                    },
                    cancellationToken: ct,
                    onProgress: _ => progressCalled = true,
                    onSuccess: _ => successCalled = true,
                    onError: _ => errorCalled = true,
                    onFinally: () => finallyCalled = true);

                Assert.True(started.Wait(TimeSpan.FromSeconds(30), ct));
                editor.SetAsset(replacement1);
                release.TrySetResult();

                AsyncProgressResult<string> result = WaitWithDoEvents(task, TimeSpan.FromSeconds(30));
                Assert.True(result.Succeeded);
                Assert.False(progressCalled);
                Assert.False(successCalled);
                Assert.False(errorCalled);
                Assert.True(finallyCalled);
            }

            // 2. Generic overload: SetAsset runs before fault (work ignores cancellation and throws).
            using (var started = new ManualResetEventSlim(false))
            {
                var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                bool errorCalled = false;
                bool finallyCalled = false;

                var task = editor.RunAssetGuardedAsync<string>(
                    editor.Coordinator,
                    "Stale Error",
                    async (_, _) =>
                    {
                        started.Set();
                        await release.Task.WaitAsync(TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
                        throw new InvalidOperationException("stale failure");
                    },
                    cancellationToken: ct,
                    onError: _ => errorCalled = true,
                    onFinally: () => finallyCalled = true);

                Assert.True(started.Wait(TimeSpan.FromSeconds(30), ct));
                editor.SetAsset(replacement2);
                release.TrySetResult();

                AsyncProgressResult<string> result = WaitWithDoEvents(task, TimeSpan.FromSeconds(30));
                Assert.NotNull(result.Error);
                Assert.False(errorCalled);
                Assert.True(finallyCalled);
            }

            // 3. Void overload: SetAsset runs before completion (work ignores cancellation).
            using (var started = new ManualResetEventSlim(false))
            {
                var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                bool progressCalled = false;
                bool successCalled = false;
                bool finallyCalled = false;

                var task = editor.RunAssetGuardedAsync(
                    editor.Coordinator,
                    "Stale Void",
                    async (progress, _) =>
                    {
                        started.Set();
                        await release.Task.WaitAsync(TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
                        progress?.Report(OperationProgress.Indeterminate("stale void progress"));
                    },
                    cancellationToken: ct,
                    onProgress: _ => progressCalled = true,
                    onSuccess: () => successCalled = true,
                    onFinally: () => finallyCalled = true);

                Assert.True(started.Wait(TimeSpan.FromSeconds(30), ct));
                editor.SetAsset(replacement3);
                release.TrySetResult();

                AsyncProgressResult<bool> result = WaitWithDoEvents(task, TimeSpan.FromSeconds(30));
                Assert.True(result.Succeeded);
                Assert.False(progressCalled);
                Assert.False(successCalled);
                Assert.True(finallyCalled);
            }

            // 4. Current asset: all callbacks execute normally.
            {
                string observedProgress = null;
                string observedSuccess = null;
                bool finallyCalled = false;

                var task = editor.RunAssetGuardedAsync(
                    editor.Coordinator,
                    "Fresh Work",
                    (progress, _) =>
                    {
                        progress?.Report(OperationProgress.Indeterminate("working"));
                        return Task.FromResult("fresh-result");
                    },
                    cancellationToken: ct,
                    onProgress: report => observedProgress = report.Status,
                    onSuccess: value => observedSuccess = value,
                    onFinally: () => finallyCalled = true);

                AsyncProgressResult<string> result = WaitWithDoEvents(task, TimeSpan.FromSeconds(30));
                Application.DoEvents();
                Assert.True(result.Succeeded);
                Assert.Equal("working", observedProgress);
                Assert.Equal("fresh-result", observedSuccess);
                Assert.True(finallyCalled);
            }

            // 5. Stale pre-modal EditorModalContext prevents async work from starting.
            {
                EditorModalContext preModalContext = editor.CaptureModalContext();
                Assert.True(editor.CanContinueModalAction(preModalContext));

                editor.SetAsset(new AssetSIMP("guarded_simp", SharpDX.Vector3.Zero, AssetTemplate.Simple_Object));
                Assert.False(editor.CanContinueModalAction(preModalContext));

                bool workExecuted = false;
                bool successCalled = false;
                var task = editor.RunAssetGuardedAsync(
                    editor.Coordinator,
                    "Stale Modal Context",
                    (_, _) =>
                    {
                        workExecuted = true;
                        return Task.FromResult("should-not-run");
                    },
                    cancellationToken: ct,
                    onSuccess: _ => successCalled = true,
                    modalContext: preModalContext);

                AsyncProgressResult<string> result = WaitWithDoEvents(task, TimeSpan.FromSeconds(30));
                Assert.False(result.Executed);
                Assert.False(workExecuted);
                Assert.False(successCalled);
            }
        });
    }

    [Fact]
    public void RunAssetGuardedAsync_SuppressesCallbacksWhenExpectedArchiveChanges_AndAllowsOnFinally()
    {
        RunOnSta(() =>
        {
            var ct = TestContext.Current.CancellationToken;
            var textAsset = new AssetSIMP("archive_guard_simp", SharpDX.Vector3.Zero, AssetTemplate.Simple_Object);

            using var archiveEditor = CreateArchiveEditor(Platform.GameCube, GameVersion.BFBB);
            Archive originalArchive = archiveEditor.archive;
            var replacementArchive = new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.Now, "replacement_archive", false, false, false);

            using var editor = new GuardedTestEditor(textAsset, archiveEditor);
            editor.Show();

            // 1. Generic overload: archive replaced while work is in flight.
            using (var started = new ManualResetEventSlim(false))
            {
                var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                bool progressCalled = false;
                bool successCalled = false;
                bool finallyCalled = false;

                var task = editor.RunAssetGuardedAsync(
                    editor.Coordinator,
                    "Archive Guarded Success",
                    async (progress, _) =>
                    {
                        started.Set();
                        await release.Task.WaitAsync(TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
                        progress?.Report(OperationProgress.Indeterminate("stale archive progress"));
                        return "stale";
                    },
                    cancellationToken: ct,
                    onProgress: _ => progressCalled = true,
                    onSuccess: _ => successCalled = true,
                    onFinally: () => finallyCalled = true,
                    expectedArchive: originalArchive);

                Assert.True(started.Wait(TimeSpan.FromSeconds(30), ct));
                archiveEditor.archive = replacementArchive;
                release.TrySetResult();

                AsyncProgressResult<string> result = WaitWithDoEvents(task, TimeSpan.FromSeconds(30));
                Assert.True(result.Succeeded);
                Assert.False(progressCalled);
                Assert.False(successCalled);
                Assert.True(finallyCalled);
            }

            // 2. Generic overload: archive cleared before error is reported.
            using (var started = new ManualResetEventSlim(false))
            {
                var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                bool errorCalled = false;
                bool finallyCalled = false;

                var task = editor.RunAssetGuardedAsync<string>(
                    editor.Coordinator,
                    "Archive Guarded Error",
                    async (_, _) =>
                    {
                        started.Set();
                        await release.Task.WaitAsync(TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
                        throw new IOException("archive changed error");
                    },
                    cancellationToken: ct,
                    onError: _ => errorCalled = true,
                    onFinally: () => finallyCalled = true,
                    expectedArchive: replacementArchive);

                Assert.True(started.Wait(TimeSpan.FromSeconds(30), ct));
                archiveEditor.archive = null;
                release.TrySetResult();

                AsyncProgressResult<string> result = WaitWithDoEvents(task, TimeSpan.FromSeconds(30));
                Assert.NotNull(result.Error);
                Assert.False(errorCalled);
                Assert.True(finallyCalled);
            }

            // 3. Void overload: archive replaced before completion.
            archiveEditor.archive = originalArchive;
            using (var started = new ManualResetEventSlim(false))
            {
                var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                bool successCalled = false;
                bool finallyCalled = false;

                var task = editor.RunAssetGuardedAsync(
                    editor.Coordinator,
                    "Archive Guarded Void",
                    async (_, _) =>
                    {
                        started.Set();
                        await release.Task.WaitAsync(TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
                    },
                    cancellationToken: ct,
                    onSuccess: () => successCalled = true,
                    onFinally: () => finallyCalled = true,
                    expectedArchive: originalArchive);

                Assert.True(started.Wait(TimeSpan.FromSeconds(30), ct));
                archiveEditor.archive = replacementArchive;
                release.TrySetResult();

                AsyncProgressResult<bool> result = WaitWithDoEvents(task, TimeSpan.FromSeconds(30));
                Assert.True(result.Succeeded);
                Assert.False(successCalled);
                Assert.True(finallyCalled);
            }
        });
    }

    [Fact]
    public void InternalSoundEditor_OnAssetReplaced_StopsPlayback_AndPlaySoundGuardsStaleErrors()
    {
        RunOnSta(() =>
        {
            var ct = TestContext.Current.CancellationToken;
            var sound1 = new AssetSound("guard_play_sfx", AssetType.Sound, GameVersion.BFBB, Platform.Xbox, [1, 2, 3, 4]);
            var sound2 = new AssetSound("guard_play_sfx", AssetType.Sound, GameVersion.BFBB, Platform.Xbox, [5, 6, 7, 8]);
            var sound3 = new AssetSound("guard_play_sfx", AssetType.Sound, GameVersion.BFBB, Platform.Xbox, [9, 10, 11, 12]);
            var sound4 = new AssetSound("guard_play_sfx", AssetType.Sound, GameVersion.BFBB, Platform.Xbox, [13, 14, 15, 16]);

            using var archiveEditor = CreateArchiveEditor(Platform.Xbox, GameVersion.BFBB);
            using var editor = new InternalSoundEditor(sound1, archiveEditor);
            editor.Show();

            // Default OnAssetReplaced calls SoundUtility_vgmstream.StopSound() safely headlessly.
            Assert.Null(Record.Exception((Action)(() => editor.SetAsset(sound2))));

            int stopCount = 0;
            editor.StopSoundAction = () => stopCount++;
            editor.SetAsset(sound3);
            Assert.Equal(1, stopCount);

            var buttonPlay = GetPrivateField<Button>(editor, "buttonPlay");

            // Stale playback error after SetAsset is suppressed, while buttonPlay is re-enabled.
            using (var started = new ManualResetEventSlim(false))
            {
                var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Exception reportedError = null;
                Task playTask = editor.PlaySoundSnapshotAsync(
                    async (_, _) =>
                    {
                        started.Set();
                        await release.Task.WaitAsync(TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
                        throw new InvalidOperationException("stale playback error");
                    },
                    ex => reportedError = ex);

                Assert.True(started.Wait(TimeSpan.FromSeconds(30), ct));
                Assert.False(buttonPlay.Enabled);

                editor.SetAsset(sound4);
                Assert.Equal(2, stopCount);
                release.TrySetResult();

                WaitWithDoEvents(playTask, TimeSpan.FromSeconds(30));
                Assert.Null(reportedError);
                Assert.True(buttonPlay.Enabled);
            }

            // Current playback error is reported and buttonPlay is re-enabled.
            {
                Exception reportedError = null;
                Task playTask = editor.PlaySoundSnapshotAsync(
                    (_, _) => Task.FromException(new InvalidOperationException("current playback error")),
                    ex => reportedError = ex);

                WaitWithDoEvents(playTask, TimeSpan.FromSeconds(30));
                Assert.NotNull(reportedError);
                Assert.Equal("current playback error", reportedError.Message);
                Assert.True(buttonPlay.Enabled);
            }
        });
    }

    [Fact]
    public void InternalSoundEditor_RunImportSoundAsync_RejectsStaleArchiveAndAsset_AndRestoresUiInOnFinally()
    {
        RunOnSta(() =>
        {
            var ct = TestContext.Current.CancellationToken;
            byte[] originalBytes = [1, 2, 3, 4];
            var sound = new AssetSound("guard_import_sfx", AssetType.Sound, GameVersion.BFBB, Platform.Xbox, (byte[])originalBytes.Clone());
            var replacementSound = new AssetSound("guard_import_sfx", AssetType.Sound, GameVersion.BFBB, Platform.Xbox, [20, 21, 22, 23]);

            using var archiveEditor = CreateArchiveEditor(Platform.Xbox, GameVersion.BFBB);
            Archive originalArchive = archiveEditor.archive;
            var replacementArchive = new Archive(Platform.Xbox, GameVersion.BFBB, DateTime.Now, "replacement_sound_archive", false, false, false);

            using var editor = new InternalSoundEditor(sound, archiveEditor);
            editor.Show();

            var statusLabel = GetPrivateField<ToolStripStatusLabel>(editor, "importSoundStatusLabel");
            var lengthLabel = GetPrivateField<ToolStripStatusLabel>(editor, "soundLengthLabel");
            var sizeLabel = GetPrivateField<ToolStripStatusLabel>(editor, "soundSizeLabel");

            // 1. Archive changes during encoding -> onSuccess suppressed, sound untouched, onFinally restores labels.
            using (var started = new ManualResetEventSlim(false))
            {
                var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Exception reportedError = null;
                var task = editor.RunImportSoundAsync(
                    originalArchive,
                    "sample.wav",
                    async (progress, _) =>
                    {
                        started.Set();
                        await release.Task.WaitAsync(TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
                        progress?.Report(OperationProgress.Indeterminate("stale encode status"));
                        return [9, 8, 7, 6];
                    },
                    ex => reportedError = ex);

                Assert.True(started.Wait(TimeSpan.FromSeconds(30), ct));
                Assert.False(lengthLabel.Visible);
                Assert.False(sizeLabel.Visible);

                archiveEditor.archive = replacementArchive;
                release.TrySetResult();

                AsyncProgressResult<byte[]> result = WaitWithDoEvents(task, TimeSpan.FromSeconds(30));
                Application.DoEvents();
                Assert.True(result.Succeeded);
                Assert.Null(reportedError);
                Assert.Equal(originalBytes, sound.Data);
                Assert.Equal("", statusLabel.Text);
                Assert.True(lengthLabel.Visible);
                Assert.True(sizeLabel.Visible);
            }

            // 2. SetAsset runs during encoding before error -> onError suppressed, onFinally restores labels.
            using (var started = new ManualResetEventSlim(false))
            {
                var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Exception reportedError = null;
                var task = editor.RunImportSoundAsync(
                    replacementArchive,
                    "sample2.wav",
                    async (_, _) =>
                    {
                        started.Set();
                        await release.Task.WaitAsync(TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
                        throw new InvalidDataException("stale encode failure");
                    },
                    ex => reportedError = ex);

                Assert.True(started.Wait(TimeSpan.FromSeconds(30), ct));
                editor.SetAsset(replacementSound);
                release.TrySetResult();

                AsyncProgressResult<byte[]> result = WaitWithDoEvents(task, TimeSpan.FromSeconds(30));
                Application.DoEvents();
                Assert.NotNull(result.Error);
                Assert.Null(reportedError);
                Assert.Equal("", statusLabel.Text);
                Assert.True(lengthLabel.Visible);
                Assert.True(sizeLabel.Visible);
            }
        });
    }

    [Fact]
    public void InternalAssetEditor_JspInfoAndWireframe_RejectsStaleCallbacks_AndCapturesPostDialogWireframeHost()
    {
        RunOnSta(() =>
        {
            var ct = TestContext.Current.CancellationToken;
            using var archiveEditor = CreateArchiveEditor(Platform.GameCube, GameVersion.BFBB);

            // 1. SetupForJSPInfo: stale onSuccess and onError are suppressed after SetAsset.
            var initialJspInfo = new AssetJSP_INFO("GUARD_JSP_INFO", GameVersion.BFBB, Platform.GameCube) { renderWareVersion = 1 };
            var replacementJspInfo = new AssetJSP_INFO("GUARD_JSP_INFO", GameVersion.BFBB, Platform.GameCube) { renderWareVersion = 2 };
            int jspChangedCount = 0;
            initialJspInfo.PropertyChanged += _ => jspChangedCount++;
            replacementJspInfo.PropertyChanged += _ => jspChangedCount++;

            using (var jspEditor = new InternalAssetEditor(initialJspInfo, archiveEditor, HeadlessNoOpProgressDialogFactory.Instance))
            {
                jspEditor.Show();

                var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Exception reportedError = null;

                try
                {
                    var staleSuccessTask = jspEditor.RunGenerateJspInfoAsync(
                        initialJspInfo,
                        async (_, _) =>
                        {
                            started.TrySetResult();
                            await release.Task.WaitAsync(TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
                            return new JspInfoBuildResult(0x0014FFFF, null, null, null, null);
                        },
                        ex => reportedError = ex);

                    WaitWithDoEvents(started.Task, TimeSpan.FromSeconds(10));
                    jspEditor.SetAsset(replacementJspInfo);
                    release.TrySetResult();

                    AsyncProgressResult<JspInfoBuildResult> result = WaitWithDoEvents(staleSuccessTask, TimeSpan.FromSeconds(10));
                    Assert.True(result.Succeeded);
                    Assert.Null(reportedError);
                    Assert.Equal(1, initialJspInfo.renderWareVersion);
                    Assert.Equal(2, replacementJspInfo.renderWareVersion);
                    Assert.Equal(0, jspChangedCount);
                }
                finally
                {
                    release.TrySetResult();
                }
            }

            // 2. SetupForWire Import & Export: stale import rejected; post-dialog export captures replacement host.
            var wire1Asset = CreateEmptyWireframe(0x88000001u, "GUARD_WIRE");
            wire1Asset.Vertices.Add(new Vector3(1f, 2f, 3f));
            var wire1 = AssetHost.FromEvilHop(wire1Asset, GameVersion.Incredibles, Platform.GameCube);

            var wire2Asset = CreateEmptyWireframe(0x88000001u, "GUARD_WIRE");
            wire2Asset.Vertices.Add(new Vector3(10f, 20f, 30f));
            wire2Asset.Vertices.Add(new Vector3(40f, 50f, 60f));
            wire2Asset.Lines.Add(new EvilHop.Assets.WireframeAsset.Line(0, 1));
            var wire2 = AssetHost.FromEvilHop(wire2Asset, GameVersion.Incredibles, Platform.GameCube);

            var wire3Asset = CreateEmptyWireframe(0x88000001u, "GUARD_WIRE");
            wire3Asset.Vertices.Add(new Vector3(7f, 8f, 9f));
            var wire3 = AssetHost.FromEvilHop(wire3Asset, GameVersion.Incredibles, Platform.GameCube);

            int wireChangedCount = 0;
            wire1.AssetPropertyChanged += _ => wireChangedCount++;
            wire2.AssetPropertyChanged += _ => wireChangedCount++;

            using (var wireEditor = new InternalAssetEditor(wire1, archiveEditor, HeadlessNoOpProgressDialogFactory.Instance))
            {
                wireEditor.Show();

                // 2a. Stale wireframe import after SetAsset must not mutate wire1 or wire2.
                {
                    var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    try
                    {
                        AssetHost capturedInitialHost = wireEditor.GetAssetHost();
                        Exception reportedError = null;
                        var importTask = wireEditor.RunWireframeImportAsync(
                            capturedInitialHost,
                            "mesh.obj",
                            async (_, _) =>
                            {
                                started.TrySetResult();
                                await release.Task.WaitAsync(TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
                                return new ParsedWireframeObj(
                                    [new Vector3(99f, 99f, 99f), new Vector3(100f, 100f, 100f), new Vector3(101f, 101f, 101f)],
                                    [new WireframeEdge(0, 1)]);
                            },
                            ex => reportedError = ex);

                        WaitWithDoEvents(started.Task, TimeSpan.FromSeconds(10));
                        wireEditor.SetAsset(wire2);
                        release.TrySetResult();

                        AsyncProgressResult<ParsedWireframeObj> importResult = WaitWithDoEvents(importTask, TimeSpan.FromSeconds(10));
                        Assert.True(importResult.Succeeded);
                        Assert.Null(reportedError);
                        Assert.Single(wire1Asset.Vertices);
                        Assert.Equal(2, wire2Asset.Vertices.Count);
                        Assert.Equal(0, wireChangedCount);
                    }
                    finally
                    {
                        release.TrySetResult();
                    }
                }

                // 2b. SetupForWire Export: SetAsset during save dialog aborts export instead of exporting replacement host (wire3).
                WireframeExportSnapshot capturedSnapshot = null;
                Exception exportError = null;

                var exportTask = wireEditor.RunWireframeExportAsync(
                    _ =>
                    {
                        wireEditor.SetAsset(wire3);
                        return "post_dialog_export.obj";
                    },
                    (snapshot, _, _) =>
                    {
                        capturedSnapshot = snapshot;
                        return Task.CompletedTask;
                    },
                    ex => exportError = ex);

                AsyncProgressResult<bool> exportResult = WaitWithDoEvents(exportTask, TimeSpan.FromSeconds(10));
                Assert.False(exportResult.Executed);
                Assert.Null(exportError);
                Assert.Null(capturedSnapshot);

                // 2c. Stale export error after SetAssetHost is suppressed.
                {
                    var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    try
                    {
                        Exception staleExportError = null;
                        var failingExportTask = wireEditor.RunWireframeExportAsync(
                            _ => "failing_export.obj",
                            async (_, _, _) =>
                            {
                                started.TrySetResult();
                                await release.Task.WaitAsync(TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
                                throw new IOException("stale export error");
                            },
                            ex => staleExportError = ex);

                        WaitWithDoEvents(started.Task, TimeSpan.FromSeconds(10));
                        wireEditor.SetAsset(wire2);
                        release.TrySetResult();

                        AsyncProgressResult<bool> failingResult = WaitWithDoEvents(failingExportTask, TimeSpan.FromSeconds(10));
                        Assert.NotNull(failingResult.Error);
                        Assert.Null(staleExportError);
                    }
                    finally
                    {
                        release.TrySetResult();
                    }
                }
            }
        });
    }

    [Fact]
    public void InternalModelEditor_GuardedAsyncSeams_SuppressStaleCallbacksOnReplaceArchiveSwitchAndClose()
    {
        RunOnSta(() =>
        {
            var ct = TestContext.Current.CancellationToken;
            byte[] modelBytes1 = CreateMinimalModelBytes(AtomicFlags.Render);
            byte[] modelBytes2 = CreateMinimalModelBytes(AtomicFlags.CollisionTest, AtomicFlags.Render);
            byte[] builtBytes = CreateMinimalModelBytes(AtomicFlags.CollisionTestAndRender);

            var model1 = new AssetMODL("guarded_model", (byte[])modelBytes1.Clone());
            var model2 = new AssetMODL("guarded_model", (byte[])modelBytes2.Clone());
            var model3 = new AssetMODL("guarded_model", (byte[])modelBytes1.Clone());

            using var archiveEditor = CreateArchiveEditor(Platform.GameCube, GameVersion.BFBB);
            Archive originalArchive = archiveEditor.archive;
            originalArchive.AddNewAsset(model1, originalArchive.GetOrCreateLayerOfType(LayerType.Model));
            var collHost = originalArchive.TableManager.GetCOLLHost(true);
            var evilColl = Assert.IsType<EvilHop.Assets.CollisionTableAsset>(collHost.EvilHopAsset);
            evilColl.Entries.Add(new EvilHop.Assets.CollisionTableAsset.Entry { ModelId = new EvilHop.Common.AssetId(model1.assetID) });

            var replacementArchive = new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.Now, "replacement_model_archive", false, false, false);
            uint expectedCollId = new AssetMODL(model1.assetName + "_COLL", modelBytes1).assetID;

            using (var editor = new InternalModelEditor(model1, archiveEditor))
            {
                editor.Show();

                // 1. RunExportModelAsync: SetAsset suppresses warnings callback on completion.
                using (var started = new ManualResetEventSlim(false))
                {
                    var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    IReadOnlyList<string> reportedWarnings = null;
                    Exception reportedError = null;

                    var task = editor.RunExportModelAsync(
                        model1.assetName,
                        async (_, _) =>
                        {
                            started.Set();
                            await release.Task.WaitAsync(TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
                            return (IReadOnlyList<string>)["stale warning"];
                        },
                        warnings => reportedWarnings = warnings,
                        ex => reportedError = ex);

                    Assert.True(started.Wait(TimeSpan.FromSeconds(30), ct));
                    editor.SetAsset(model2);
                    release.TrySetResult();

                    AsyncProgressResult<IReadOnlyList<string>> result = WaitWithDoEvents(task, TimeSpan.FromSeconds(30));
                    Assert.True(result.Succeeded);
                    Assert.Null(reportedWarnings);
                    Assert.Null(reportedError);
                }

                // 2. RunExportModelAsync: SetAsset suppresses error callback on fault.
                using (var started = new ManualResetEventSlim(false))
                {
                    var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    Exception reportedError = null;
                    var task = editor.RunExportModelAsync(
                        model2.assetName,
                        async (_, _) =>
                        {
                            started.Set();
                            await release.Task.WaitAsync(TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
                            throw new IOException("stale model export error");
                        },
                        _ => { },
                        ex => reportedError = ex);

                    Assert.True(started.Wait(TimeSpan.FromSeconds(30), ct));
                    editor.SetAsset(model3);
                    release.TrySetResult();

                    AsyncProgressResult<IReadOnlyList<string>> result = WaitWithDoEvents(task, TimeSpan.FromSeconds(30));
                    Assert.NotNull(result.Error);
                    Assert.Null(reportedError);
                }

                // 3. RunBuildCollisionTreeAsync: SetAsset suppresses stale onSuccess mutation.
                using (var started = new ManualResetEventSlim(false))
                {
                    var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    Exception reportedError = null;
                    var task = editor.RunBuildCollisionTreeAsync(
                        model3.assetName,
                        async (_, _) =>
                        {
                            started.Set();
                            await release.Task.WaitAsync(TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
                            return (builtBytes, new RWVersion(3, 5, 0, 0));
                        },
                        ex => reportedError = ex);

                    Assert.True(started.Wait(TimeSpan.FromSeconds(30), ct));
                    editor.SetAsset(model1);
                    release.TrySetResult();

                    AsyncProgressResult<(byte[] Data, RWVersion RenderWareVersion)> result = WaitWithDoEvents(task, TimeSpan.FromSeconds(30));
                    Assert.True(result.Succeeded);
                    Assert.Null(reportedError);
                    Assert.Equal(modelBytes1, model1.Data);
                    Assert.Equal(modelBytes1, model3.Data);
                }

                // 4. RunImportCollisionModelAsync: archive switch suppresses ApplyImportedCollisionBytes and onError.
                using (var started = new ManualResetEventSlim(false))
                {
                    var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    Exception reportedError = null;
                    var task = editor.RunImportCollisionModelAsync(
                        originalArchive,
                        "coll.obj",
                        async (_, _) =>
                        {
                            started.Set();
                            await release.Task.WaitAsync(TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
                            return modelBytes1;
                        },
                        ex => reportedError = ex);

                    Assert.True(started.Wait(TimeSpan.FromSeconds(30), ct));
                    archiveEditor.archive = replacementArchive;
                    release.TrySetResult();

                    AsyncProgressResult<byte[]> result = WaitWithDoEvents(task, TimeSpan.FromSeconds(30));
                    Assert.True(result.Succeeded);
                    Assert.Null(reportedError);
                    Assert.False(originalArchive.ContainsAsset(expectedCollId));
                    Assert.False(replacementArchive.ContainsAsset(expectedCollId));
                }

                // 5. RunExportModelAsync: closing editor during export suppresses error callback.
                using (var started = new ManualResetEventSlim(false))
                {
                    var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    Exception reportedError = null;
                    var task = editor.RunExportModelAsync(
                        model1.assetName,
                        async (_, _) =>
                        {
                            started.Set();
                            await release.Task.WaitAsync(TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
                            throw new IOException("closed model export error");
                        },
                        _ => { },
                        ex => reportedError = ex);

                    Assert.True(started.Wait(TimeSpan.FromSeconds(30), ct));
                    editor.Close();
                    Application.DoEvents();
                    release.TrySetResult();

                    AsyncProgressResult<IReadOnlyList<string>> result = WaitWithDoEvents(task, TimeSpan.FromSeconds(30));
                    Assert.NotNull(result.Error);
                    Assert.Null(reportedError);
                }
            }
        });
    }

    [Fact]
    public void InternalCollModelEditor_GuardedAsyncSeams_SuppressStaleCallbacksOnReplaceAndClose()
    {
        RunOnSta(() =>
        {
            var ct = TestContext.Current.CancellationToken;
            byte[] collBytes1 = CreateMinimalModelBytes(AtomicFlags.Render);
            byte[] collBytes2 = CreateMinimalModelBytes(AtomicFlags.CollisionTest, AtomicFlags.Render);
            byte[] importedBytes = CreateMinimalModelBytes(AtomicFlags.CollisionTestAndRender);

            var coll1 = new AssetMODL("guarded_coll", (byte[])collBytes1.Clone());
            var coll2 = new AssetMODL("guarded_coll", (byte[])collBytes2.Clone());
            var coll3 = new AssetMODL("guarded_coll", (byte[])collBytes1.Clone());

            using var archiveEditor = CreateArchiveEditor(Platform.GameCube, GameVersion.BFBB);
            using var editor = new InternalCollModelEditor(coll1, archiveEditor);
            editor.Show();

            // 1. RunExportCollisionModelAsync: SetAsset suppresses onError.
            using (var started = new ManualResetEventSlim(false))
            {
                var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Exception reportedError = null;
                var task = editor.RunExportCollisionModelAsync(
                    coll1.assetName,
                    async (_, _) =>
                    {
                        started.Set();
                        await release.Task.WaitAsync(TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
                        throw new IOException("stale coll export error");
                    },
                    ex => reportedError = ex);

                Assert.True(started.Wait(TimeSpan.FromSeconds(30), ct));
                editor.SetAsset(coll2);
                release.TrySetResult();

                AsyncProgressResult<bool> result = WaitWithDoEvents(task, TimeSpan.FromSeconds(30));
                Assert.NotNull(result.Error);
                Assert.Null(reportedError);
            }

            // 2. RunImportCollisionModelAsync: SetAsset suppresses stale onSuccess mutation.
            using (var started = new ManualResetEventSlim(false))
            {
                var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Exception reportedError = null;
                var task = editor.RunImportCollisionModelAsync(
                    "coll.obj",
                    async (_, _) =>
                    {
                        started.Set();
                        await release.Task.WaitAsync(TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
                        return importedBytes;
                    },
                    ex => reportedError = ex);

                Assert.True(started.Wait(TimeSpan.FromSeconds(30), ct));
                editor.SetAsset(coll3);
                release.TrySetResult();

                AsyncProgressResult<byte[]> result = WaitWithDoEvents(task, TimeSpan.FromSeconds(30));
                Assert.True(result.Succeeded);
                Assert.Null(reportedError);
                Assert.Equal(collBytes2, coll2.Data);
                Assert.Equal(collBytes1, coll3.Data);
            }

            // 3. RunBuildCollisionTreeAsync: SetAsset suppresses stale onSuccess mutation.
            using (var started = new ManualResetEventSlim(false))
            {
                var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Exception reportedError = null;
                var task = editor.RunBuildCollisionTreeAsync(
                    coll3.assetName,
                    async (_, _) =>
                    {
                        started.Set();
                        await release.Task.WaitAsync(TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
                        return (importedBytes, new RWVersion(3, 5, 0, 0));
                    },
                    ex => reportedError = ex);

                Assert.True(started.Wait(TimeSpan.FromSeconds(30), ct));
                editor.SetAsset(coll1);
                release.TrySetResult();

                AsyncProgressResult<(byte[] Data, RWVersion RenderWareVersion)> result = WaitWithDoEvents(task, TimeSpan.FromSeconds(30));
                Assert.True(result.Succeeded);
                Assert.Null(reportedError);
                Assert.Equal(collBytes1, coll1.Data);
                Assert.Equal(collBytes1, coll3.Data);
            }

            // 4. RunExportCollisionModelAsync: Close() suppresses onError.
            using (var started = new ManualResetEventSlim(false))
            {
                var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Exception reportedError = null;
                var task = editor.RunExportCollisionModelAsync(
                    coll1.assetName,
                    async (_, _) =>
                    {
                        started.Set();
                        await release.Task.WaitAsync(TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
                        throw new IOException("closed coll export error");
                    },
                    ex => reportedError = ex);

                Assert.True(started.Wait(TimeSpan.FromSeconds(30), ct));
                editor.Close();
                Application.DoEvents();
                release.TrySetResult();

                AsyncProgressResult<bool> result = WaitWithDoEvents(task, TimeSpan.FromSeconds(30));
                Assert.NotNull(result.Error);
                Assert.Null(reportedError);
            }
        });
    }

    [Fact]
    public void InternalTextureEditor_GuardedAsyncSeams_SuppressStaleCallbacks_AndDisposeBitmapCopyOnAllPaths()
    {
        RunOnSta(() =>
        {
            var ct = TestContext.Current.CancellationToken;
            byte[] txdBytes1 = CreateMinimalTextureDictionaryBytes("guarded_tex", [0xFF, 0x00, 0x00, 0xFF]);
            byte[] txdBytes2 = CreateMinimalTextureDictionaryBytes("guarded_tex", [0x00, 0xFF, 0x00, 0xFF]);
            byte[] importedBytes = CreateMinimalTextureDictionaryBytes("guarded_tex", [0x00, 0x00, 0xFF, 0xFF]);

            var tex1 = new AssetRWTX("guarded_tex", (byte[])txdBytes1.Clone());
            var tex2 = new AssetRWTX("guarded_tex", (byte[])txdBytes2.Clone());

            using var archiveEditor = CreateArchiveEditor(Platform.GameCube, GameVersion.BFBB);
            Archive originalArchive = archiveEditor.archive;
            var replacementArchive = new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.Now, "replacement_tex_archive", false, false, false);

            using var editor = new InternalTextureEditor(tex1, archiveEditor, HeadlessNoOpProgressDialogFactory.Instance);
            editor.Show();

            // 1. RunExportTextureAsync: failure while current reports error AND disposes bitmapCopy.
            {
                var bitmapCopy = new Bitmap(2, 2, PixelFormat.Format32bppArgb);
                Exception reportedError = null;
                var task = editor.RunExportTextureAsync(
                    tex1.assetName,
                    "ignored.png",
                    serializedPayload: null,
                    bitmapCopy: bitmapCopy,
                    imageFormat: ImageFormat.Png,
                    onError: ex => reportedError = ex,
                    cancellationToken: ct,
                    exportWorkAsync: (_, _) => Task.FromException(new IOException("current texture export failure")));

                AsyncProgressResult<bool> result = WaitWithDoEvents(task, TimeSpan.FromSeconds(10));
                Assert.NotNull(result.Error);
                Assert.NotNull(reportedError);
                Assert.Equal("current texture export failure", reportedError.Message);
                Assert.Throws<ArgumentException>(() => _ = bitmapCopy.Width);
            }

            // 2. RunExportTextureAsync: cancellation suppresses onError AND disposes bitmapCopy.
            using (var cts = new CancellationTokenSource())
            {
                cts.Cancel();
                var bitmapCopy = new Bitmap(2, 2, PixelFormat.Format32bppArgb);
                Exception reportedError = null;
                var task = editor.RunExportTextureAsync(
                    tex1.assetName,
                    "cancelled.png",
                    serializedPayload: null,
                    bitmapCopy: bitmapCopy,
                    imageFormat: ImageFormat.Png,
                    onError: ex => reportedError = ex,
                    cancellationToken: cts.Token);

                AsyncProgressResult<bool> result = WaitWithDoEvents(task, TimeSpan.FromSeconds(10));
                Assert.True(result.Canceled);
                Assert.Null(reportedError);
                Assert.Throws<ArgumentException>(() => _ = bitmapCopy.Width);
            }

            // 3. RunExportTextureAsync: SetAsset suppresses onError AND disposes bitmapCopy.
            {
                var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                try
                {
                    var bitmapCopy = new Bitmap(2, 2, PixelFormat.Format32bppArgb);
                    Exception reportedError = null;
                    var task = editor.RunExportTextureAsync(
                        tex1.assetName,
                        "rebound.png",
                        serializedPayload: null,
                        bitmapCopy: bitmapCopy,
                        imageFormat: ImageFormat.Png,
                        onError: ex => reportedError = ex,
                        cancellationToken: ct,
                        exportWorkAsync: async (_, _) =>
                        {
                            started.TrySetResult();
                            await release.Task.WaitAsync(TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
                            throw new IOException("stale texture export error");
                        });

                    WaitWithDoEvents(started.Task, TimeSpan.FromSeconds(10));
                    editor.SetAsset(tex2);
                    release.TrySetResult();

                    AsyncProgressResult<bool> result = WaitWithDoEvents(task, TimeSpan.FromSeconds(10));
                    Assert.NotNull(result.Error);
                    Assert.Null(reportedError);
                    Assert.Throws<ArgumentException>(() => _ = bitmapCopy.Width);
                }
                finally
                {
                    release.TrySetResult();
                }
            }

            // 4. RunImportTextureAsync: archive switch suppresses ReplaceDictionary and onError.
            {
                var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                try
                {
                    int changedCount = 0;
                    tex2.PropertyChanged += _ => changedCount++;
                    Exception reportedError = null;

                    var task = editor.RunImportTextureAsync(
                        originalArchive,
                        "import.png",
                        async (_, _) =>
                        {
                            started.TrySetResult();
                            await release.Task.WaitAsync(TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
                            return importedBytes;
                        },
                        ex => reportedError = ex);

                    WaitWithDoEvents(started.Task, TimeSpan.FromSeconds(10));
                    archiveEditor.archive = replacementArchive;
                    release.TrySetResult();

                    AsyncProgressResult<byte[]> result = WaitWithDoEvents(task, TimeSpan.FromSeconds(10));
                    Assert.True(result.Succeeded);
                    Assert.Null(reportedError);
                    Assert.Equal(0, changedCount);
                }
                finally
                {
                    release.TrySetResult();
                }
            }

            // 5. RunImportTextureAsync: SetAsset suppresses onError.
            {
                var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                try
                {
                    Exception reportedError = null;
                    var task = editor.RunImportTextureAsync(
                        replacementArchive,
                        "import_fail.png",
                        async (_, _) =>
                        {
                            started.TrySetResult();
                            await release.Task.WaitAsync(TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
                            throw new InvalidDataException("stale texture import error");
                        },
                        ex => reportedError = ex);

                    WaitWithDoEvents(started.Task, TimeSpan.FromSeconds(10));
                    editor.SetAsset(tex1);
                    release.TrySetResult();

                    AsyncProgressResult<byte[]> result = WaitWithDoEvents(task, TimeSpan.FromSeconds(10));
                    Assert.NotNull(result.Error);
                    Assert.Null(reportedError);
                }
                finally
                {
                    release.TrySetResult();
                }
            }

            // 6. RunExportTextureAsync: closing editor during export suppresses onError AND disposes bitmapCopy.
            {
                var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                try
                {
                    var bitmapCopy = new Bitmap(2, 2, PixelFormat.Format32bppArgb);
                    Exception reportedError = null;
                    var task = editor.RunExportTextureAsync(
                        tex1.assetName,
                        "closed.png",
                        serializedPayload: null,
                        bitmapCopy: bitmapCopy,
                        imageFormat: ImageFormat.Png,
                        onError: ex => reportedError = ex,
                        cancellationToken: ct,
                        exportWorkAsync: async (_, _) =>
                        {
                            started.TrySetResult();
                            await release.Task.WaitAsync(TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
                            throw new IOException("closed texture export error");
                        });

                    WaitWithDoEvents(started.Task, TimeSpan.FromSeconds(10));
                    editor.Close();
                    Application.DoEvents();
                    release.TrySetResult();

                    AsyncProgressResult<bool> result = WaitWithDoEvents(task, TimeSpan.FromSeconds(10));
                    Assert.NotNull(result.Error);
                    Assert.Null(reportedError);
                    Assert.Throws<ArgumentException>(() => _ = bitmapCopy.Width);
                }
                finally
                {
                    release.TrySetResult();
                }
            }

            // 7. RunExportTextureAsync: early exit after close still disposes bitmapCopy.
            {
                var bitmapCopy = new Bitmap(2, 2, PixelFormat.Format32bppArgb);
                Exception reportedError = null;
                var task = editor.RunExportTextureAsync(
                    tex1.assetName,
                    "already_closed.png",
                    serializedPayload: null,
                    bitmapCopy: bitmapCopy,
                    imageFormat: ImageFormat.Png,
                    onError: ex => reportedError = ex,
                    cancellationToken: ct);

                AsyncProgressResult<bool> result = WaitWithDoEvents(task, TimeSpan.FromSeconds(10));
                Assert.False(result.Executed);
                Assert.Null(reportedError);
                Assert.Throws<ArgumentException>(() => _ = bitmapCopy.Width);
            }
        });
    }

    [Fact]
    public void InternalTextureEditor_SetAsset_RefreshesPreviewAndExportCloneFromReplacementTexture()
    {
        RunOnSta(() =>
        {
            byte[] initialTxdBytes = CreateMinimalTextureDictionaryBytes("rebind_preview_tex", 1, 1, [0x00, 0x00, 0xFF, 0xFF]);
            byte[] replacementPixels = new byte[2 * 3 * 4];
            for (int i = 0; i < replacementPixels.Length; i += 4)
            {
                replacementPixels[i] = 0x00;
                replacementPixels[i + 1] = 0xFF;
                replacementPixels[i + 2] = 0x00;
                replacementPixels[i + 3] = 0xFF;
            }
            byte[] replacementTxdBytes = CreateMinimalTextureDictionaryBytes("rebind_preview_tex", 2, 3, replacementPixels);

            var initialAsset = new AssetRWTX("rebind_preview_tex", (byte[])initialTxdBytes.Clone());
            var replacementAsset = new AssetRWTX("rebind_preview_tex", (byte[])replacementTxdBytes.Clone());

            using var archiveEditor = CreateArchiveEditor(Platform.GameCube, GameVersion.BFBB);
            using var editor = new InternalTextureEditor(initialAsset, archiveEditor, HeadlessNoOpProgressDialogFactory.Instance);
            editor.Show();
            editor.RefreshPropertyGrid();

            var pictureBox = GetPrivateField<PictureBox>(editor, "pictureBox1");
            var previewController = GetPrivateField<TexturePreviewController>(editor, "previewController");

            WaitUntilWithDoEvents(
                () => !previewController.IsPreviewDirty &&
                      !previewController.IsRunning &&
                      !GetPrivateField<bool>(previewController, "decodeLoopActive") &&
                      pictureBox.Image is Bitmap bmp &&
                      bmp.Width == 1 &&
                      bmp.Height == 1,
                TimeSpan.FromSeconds(10),
                "Initial texture preview did not render.");

            var initialBitmap = Assert.IsType<Bitmap>(pictureBox.Image);
            Assert.Equal(1, initialBitmap.Width);
            Assert.Equal(1, initialBitmap.Height);
            var initialPixel = initialBitmap.GetPixel(0, 0);
            Assert.Equal(255, initialPixel.R);
            Assert.Equal(0, initialPixel.G);
            Assert.Equal(0, initialPixel.B);
            Assert.Equal(255, initialPixel.A);

            editor.SetAsset(replacementAsset);

            WaitUntilWithDoEvents(
                () => !previewController.IsPreviewDirty &&
                      !previewController.IsRunning &&
                      !GetPrivateField<bool>(previewController, "decodeLoopActive") &&
                      pictureBox.Image is Bitmap bmp &&
                      bmp.Width == 2 &&
                      bmp.Height == 3,
                TimeSpan.FromSeconds(10),
                "Rebound texture preview did not update to 2x3 bitmap.");

            var reboundBitmap = Assert.IsType<Bitmap>(pictureBox.Image);
            Assert.Equal(2, reboundBitmap.Width);
            Assert.Equal(3, reboundBitmap.Height);
            var reboundPixel = reboundBitmap.GetPixel(0, 0);
            Assert.Equal(0, reboundPixel.R);
            Assert.Equal(255, reboundPixel.G);
            Assert.Equal(0, reboundPixel.B);
            Assert.Equal(255, reboundPixel.A);

            Assert.True(previewController.TryCloneForExport(replacementAsset.Native, out Bitmap exportCopy, out Exception cloneError));
            Assert.Null(cloneError);
            using (exportCopy)
            {
                Assert.NotNull(exportCopy);
                Assert.Equal(2, exportCopy.Width);
                Assert.Equal(3, exportCopy.Height);
                var exportPixel = exportCopy.GetPixel(0, 0);
                Assert.Equal(0, exportPixel.R);
                Assert.Equal(255, exportPixel.G);
                Assert.Equal(0, exportPixel.B);
                Assert.Equal(255, exportPixel.A);
            }

            Assert.False(previewController.TryCloneForExport(initialAsset.Native, out Bitmap staleExportCopy, out Exception staleCloneError));
            Assert.Null(staleExportCopy);
            Assert.Null(staleCloneError);
        });
    }

    [Fact]
    public void InternalTextureEditor_SetAsset_ReleasesReferencesToInitialAsset()
    {
        RunOnSta(() =>
        {
            byte[] initialTxdBytes = CreateMinimalTextureDictionaryBytes("rebind_ref_tex", 1, 1, [0x00, 0x00, 0xFF, 0xFF]);
            byte[] replacementTxdBytes = CreateMinimalTextureDictionaryBytes("rebind_ref_tex", 1, 1, [0x00, 0xFF, 0x00, 0xFF]);
            var initialAsset = new AssetRWTX("rebind_ref_tex", (byte[])initialTxdBytes.Clone());
            var replacementAsset = new AssetRWTX("rebind_ref_tex", (byte[])replacementTxdBytes.Clone());

            using var archiveEditor = CreateArchiveEditor(Platform.GameCube, GameVersion.BFBB);
            using var editor = new InternalTextureEditor(initialAsset, archiveEditor, HeadlessNoOpProgressDialogFactory.Instance);
            editor.Show();
            editor.RefreshPropertyGrid();

            var previewController = GetPrivateField<TexturePreviewController>(editor, "previewController");
            var propertyGrid = GetPrivateField<PropertyGrid>(editor, "propertyGridAsset");
            var getLatestNative = GetPrivateField<Func<TextureNative_0015>>(previewController, "getLatestNative");

            WaitUntilWithDoEvents(
                () => !previewController.IsPreviewDirty &&
                      !previewController.IsRunning &&
                      !GetPrivateField<bool>(previewController, "decodeLoopActive"),
                TimeSpan.FromSeconds(10),
                "Initial preview decode did not settle.");

            // getLatestNative must bind directly to the editor instance rather than a closure capturing the constructor parameter.
            Assert.Same(editor, getLatestNative.Target);
            Assert.Same(initialAsset.Native, getLatestNative());

            editor.SetAsset(replacementAsset);

            WaitUntilWithDoEvents(
                () => !previewController.IsPreviewDirty &&
                      !previewController.IsRunning &&
                      !GetPrivateField<bool>(previewController, "decodeLoopActive"),
                TimeSpan.FromSeconds(10),
                "Rebound preview decode did not settle.");

            Assert.Same(replacementAsset, editor.GetAsset());
            Assert.Same(replacementAsset, editor.GetAssetHost().LegacyAsset);
            var selectedDescriptor = Assert.IsType<DynamicTypeDescriptor>(propertyGrid.SelectedObject);
            Assert.Same(replacementAsset, selectedDescriptor.Component);

            Assert.Same(editor, getLatestNative.Target);
            Assert.Same(replacementAsset.Native, getLatestNative());
            var lastQuickKey = previewController.LastDecodedQuickKey;
            Assert.True(lastQuickKey.HasValue);
            Assert.Same(replacementAsset.Native, lastQuickKey.Value.Native);
        });
    }

    private static byte[] CreateMinimalModelBytes(params AtomicFlags[] flags)
    {
        var atomics = flags.Select(f => new Atomic_0014
        {
            atomicStruct = new AtomicStruct_0001(0, 0, f),
            atomicExtension = new Extension_0003()
        }).ToArray();

        var clump = new Clump_0010(
            new FrameList_000E(Array.Empty<Frame>(), Array.Empty<Extension_0003>()),
            new GeometryList_001A(Array.Empty<Geometry_000F>()),
            atomics,
            new Extension_0003(Array.Empty<RWSection>()));

        return RenderWareModelSectionUtility.ExportSections([clump], new RWVersion(3, 5, 0, 0), treatStuffAsByteArray: false);
    }

    private static byte[] CreateMinimalTextureDictionaryBytes(string name, byte[] pixelBgra) =>
        CreateMinimalTextureDictionaryBytes(name, 1, 1, pixelBgra);

    private static byte[] CreateMinimalTextureDictionaryBytes(string name, short width, short height, byte[] pixelBgra)
    {
        var texNative = new TextureNative_0015
        {
            textureNativeStruct = new TextureNativeStruct_0001
            {
                platformType = TexturePlatformID.PCD3D8,
                textureName = name,
                alphaName = "",
                width = width,
                height = height,
                bitDepth = 32,
                mipMapCount = 1,
                type = 4,
                rasterFormatFlags = TextureRasterFormat.RASTER_C8888,
                hasAlpha = true,
                mipMaps = [new MipMapEntry(pixelBgra.Length, pixelBgra)]
            },
            textureNativeExtension = new Extension_0003()
        };

        return ReadFileMethods.ExportRenderWareFile(
            new TextureDictionary_0016([texNative]),
            new RWVersion(3, 5, 0, 0));
    }

    private static EvilHop.Assets.WireframeAsset CreateEmptyWireframe(uint assetId, string name) =>
        new()
        {
            Id = new EvilHop.Common.AssetId(assetId),
            Name = name
        };

    private static ArchiveEditor CreateArchiveEditor(Platform platform, GameVersion game) =>
        new(null, null)
        {
            archive = new Archive(platform, game, DateTime.Now, "editor_async_guard_test", false, false, false),
        };

    private static T GetPrivateField<T>(object target, string fieldName)
    {
        var field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        return (T)field.GetValue(target);
    }

    private static void WaitUntilWithDoEvents(Func<bool> condition, TimeSpan timeout, string failureMessage = "Expected WinForms condition was not satisfied within timeout.")
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!condition() && DateTime.UtcNow < deadline)
        {
            Application.DoEvents();
            Thread.Sleep(5);
        }

        Assert.True(condition(), failureMessage);
    }

    private static void WaitWithDoEvents(Task task, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!task.IsCompleted && DateTime.UtcNow < deadline)
        {
            Application.DoEvents();
            Thread.Sleep(5);
        }

        Assert.True(task.IsCompleted, "Async WinForms task did not complete within timeout.");
        task.GetAwaiter().GetResult();
    }

    private static T WaitWithDoEvents<T>(Task<T> task, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!task.IsCompleted && DateTime.UtcNow < deadline)
        {
            Application.DoEvents();
            Thread.Sleep(5);
        }

        Assert.True(task.IsCompleted, "Async WinForms task did not complete within timeout.");
        return task.GetAwaiter().GetResult();
    }

    private static void RunOnSta(Action action, TimeSpan? timeout = null)
    {
        Exception failure = null;
        var thread = new Thread(() =>
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException, threadScope: true);

            var previousSyncContext = SynchronizationContext.Current;
            using var winFormsSyncContext = new WindowsFormsSynchronizationContext();
            SynchronizationContext.SetSynchronizationContext(winFormsSyncContext);

            var previousArchiveManager = Program.ArchiveManager;
            var previousNameRepository = Program.NameRepository;
            var previousUndoBuffer = Program.UndoBuffer;
            var previousRenderer = Program.Renderer;
            try
            {
                Program.ArchiveManager = new ArchiveEditorManager();
                Program.NameRepository = new NameRepository();
                Program.UndoBuffer = new UndoBuffer();
                Program.Renderer = null;
                action();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
            finally
            {
                Program.ArchiveManager = previousArchiveManager;
                Program.NameRepository = previousNameRepository;
                Program.UndoBuffer = previousUndoBuffer;
                Program.Renderer = previousRenderer;
                SynchronizationContext.SetSynchronizationContext(previousSyncContext);
            }
        });
        thread.IsBackground = true;
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(timeout ?? TimeSpan.FromSeconds(30)), "STA test did not complete within timeout.");
        if (failure != null)
            ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
