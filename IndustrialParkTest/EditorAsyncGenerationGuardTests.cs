using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using IndustrialPark.Undo;
using System;
using System.IO;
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
            var initialAsset = new AssetTEXT("guarded_text") { Text = "v1" };
            var replacement1 = new AssetTEXT("guarded_text") { Text = "v2" };
            var replacement2 = new AssetTEXT("guarded_text") { Text = "v3" };
            var replacement3 = new AssetTEXT("guarded_text") { Text = "v4" };

            using var archiveEditor = CreateArchiveEditor(Platform.GameCube, GameVersion.BFBB);
            using var editor = new GuardedTestEditor(initialAsset, archiveEditor);
            editor.Show();

            // 1. Generic overload: SetAsset runs before completion (work ignores cancellation).
            using (var started = new ManualResetEventSlim(false))
            using (var release = new ManualResetEventSlim(false))
            {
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
                        await Task.Run(() => release.Wait(TimeSpan.FromSeconds(5), ct), ct).ConfigureAwait(false);
                        progress?.Report(OperationProgress.Indeterminate("stale progress"));
                        return "stale-result";
                    },
                    cancellationToken: ct,
                    onProgress: _ => progressCalled = true,
                    onSuccess: _ => successCalled = true,
                    onError: _ => errorCalled = true,
                    onFinally: () => finallyCalled = true);

                Assert.True(started.Wait(TimeSpan.FromSeconds(5), ct));
                editor.SetAsset(replacement1);
                release.Set();

                AsyncProgressResult<string> result = WaitWithDoEvents(task, TimeSpan.FromSeconds(5));
                Assert.True(result.Succeeded);
                Assert.False(progressCalled);
                Assert.False(successCalled);
                Assert.False(errorCalled);
                Assert.True(finallyCalled);
            }

            // 2. Generic overload: SetAsset runs before fault (work ignores cancellation and throws).
            using (var started = new ManualResetEventSlim(false))
            using (var release = new ManualResetEventSlim(false))
            {
                bool errorCalled = false;
                bool finallyCalled = false;

                var task = editor.RunAssetGuardedAsync<string>(
                    editor.Coordinator,
                    "Stale Error",
                    async (_, _) =>
                    {
                        started.Set();
                        await Task.Run(() => release.Wait(TimeSpan.FromSeconds(5), ct), ct).ConfigureAwait(false);
                        throw new InvalidOperationException("stale failure");
                    },
                    cancellationToken: ct,
                    onError: _ => errorCalled = true,
                    onFinally: () => finallyCalled = true);

                Assert.True(started.Wait(TimeSpan.FromSeconds(5), ct));
                editor.SetAsset(replacement2);
                release.Set();

                AsyncProgressResult<string> result = WaitWithDoEvents(task, TimeSpan.FromSeconds(5));
                Assert.NotNull(result.Error);
                Assert.False(errorCalled);
                Assert.True(finallyCalled);
            }

            // 3. Void overload: SetAsset runs before completion (work ignores cancellation).
            using (var started = new ManualResetEventSlim(false))
            using (var release = new ManualResetEventSlim(false))
            {
                bool progressCalled = false;
                bool successCalled = false;
                bool finallyCalled = false;

                var task = editor.RunAssetGuardedAsync(
                    editor.Coordinator,
                    "Stale Void",
                    async (progress, _) =>
                    {
                        started.Set();
                        await Task.Run(() => release.Wait(TimeSpan.FromSeconds(5), ct), ct).ConfigureAwait(false);
                        progress?.Report(OperationProgress.Indeterminate("stale void progress"));
                    },
                    cancellationToken: ct,
                    onProgress: _ => progressCalled = true,
                    onSuccess: () => successCalled = true,
                    onFinally: () => finallyCalled = true);

                Assert.True(started.Wait(TimeSpan.FromSeconds(5), ct));
                editor.SetAsset(replacement3);
                release.Set();

                AsyncProgressResult<bool> result = WaitWithDoEvents(task, TimeSpan.FromSeconds(5));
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

                AsyncProgressResult<string> result = WaitWithDoEvents(task, TimeSpan.FromSeconds(5));
                Application.DoEvents();
                Assert.True(result.Succeeded);
                Assert.Equal("working", observedProgress);
                Assert.Equal("fresh-result", observedSuccess);
                Assert.True(finallyCalled);
            }
        });
    }

    [Fact]
    public void RunAssetGuardedAsync_SuppressesCallbacksWhenExpectedArchiveChanges_AndAllowsOnFinally()
    {
        RunOnSta(() =>
        {
            var ct = TestContext.Current.CancellationToken;
            var textAsset = new AssetTEXT("archive_guard_text") { Text = "v1" };

            using var archiveEditor = CreateArchiveEditor(Platform.GameCube, GameVersion.BFBB);
            Archive originalArchive = archiveEditor.archive;
            var replacementArchive = new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.Now, "replacement_archive", false, false, false);

            using var editor = new GuardedTestEditor(textAsset, archiveEditor);
            editor.Show();

            // 1. Generic overload: archive replaced while work is in flight.
            using (var started = new ManualResetEventSlim(false))
            using (var release = new ManualResetEventSlim(false))
            {
                bool progressCalled = false;
                bool successCalled = false;
                bool finallyCalled = false;

                var task = editor.RunAssetGuardedAsync(
                    editor.Coordinator,
                    "Archive Guarded Success",
                    async (progress, _) =>
                    {
                        started.Set();
                        await Task.Run(() => release.Wait(TimeSpan.FromSeconds(5), ct), ct).ConfigureAwait(false);
                        progress?.Report(OperationProgress.Indeterminate("stale archive progress"));
                        return "stale";
                    },
                    cancellationToken: ct,
                    onProgress: _ => progressCalled = true,
                    onSuccess: _ => successCalled = true,
                    onFinally: () => finallyCalled = true,
                    expectedArchive: originalArchive);

                Assert.True(started.Wait(TimeSpan.FromSeconds(5), ct));
                archiveEditor.archive = replacementArchive;
                release.Set();

                AsyncProgressResult<string> result = WaitWithDoEvents(task, TimeSpan.FromSeconds(5));
                Assert.True(result.Succeeded);
                Assert.False(progressCalled);
                Assert.False(successCalled);
                Assert.True(finallyCalled);
            }

            // 2. Generic overload: archive cleared before error is reported.
            using (var started = new ManualResetEventSlim(false))
            using (var release = new ManualResetEventSlim(false))
            {
                bool errorCalled = false;
                bool finallyCalled = false;

                var task = editor.RunAssetGuardedAsync<string>(
                    editor.Coordinator,
                    "Archive Guarded Error",
                    async (_, _) =>
                    {
                        started.Set();
                        await Task.Run(() => release.Wait(TimeSpan.FromSeconds(5), ct), ct).ConfigureAwait(false);
                        throw new IOException("archive changed error");
                    },
                    cancellationToken: ct,
                    onError: _ => errorCalled = true,
                    onFinally: () => finallyCalled = true,
                    expectedArchive: replacementArchive);

                Assert.True(started.Wait(TimeSpan.FromSeconds(5), ct));
                archiveEditor.archive = null;
                release.Set();

                AsyncProgressResult<string> result = WaitWithDoEvents(task, TimeSpan.FromSeconds(5));
                Assert.NotNull(result.Error);
                Assert.False(errorCalled);
                Assert.True(finallyCalled);
            }

            // 3. Void overload: archive replaced before completion.
            archiveEditor.archive = originalArchive;
            using (var started = new ManualResetEventSlim(false))
            using (var release = new ManualResetEventSlim(false))
            {
                bool successCalled = false;
                bool finallyCalled = false;

                var task = editor.RunAssetGuardedAsync(
                    editor.Coordinator,
                    "Archive Guarded Void",
                    async (_, _) =>
                    {
                        started.Set();
                        await Task.Run(() => release.Wait(TimeSpan.FromSeconds(5), ct), ct).ConfigureAwait(false);
                    },
                    cancellationToken: ct,
                    onSuccess: () => successCalled = true,
                    onFinally: () => finallyCalled = true,
                    expectedArchive: originalArchive);

                Assert.True(started.Wait(TimeSpan.FromSeconds(5), ct));
                archiveEditor.archive = replacementArchive;
                release.Set();

                AsyncProgressResult<bool> result = WaitWithDoEvents(task, TimeSpan.FromSeconds(5));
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
            using (var release = new ManualResetEventSlim(false))
            {
                Exception reportedError = null;
                Task playTask = editor.PlaySoundSnapshotAsync(
                    async (_, _) =>
                    {
                        started.Set();
                        await Task.Run(() => release.Wait(TimeSpan.FromSeconds(5), ct), ct).ConfigureAwait(false);
                        throw new InvalidOperationException("stale playback error");
                    },
                    ex => reportedError = ex);

                Assert.True(started.Wait(TimeSpan.FromSeconds(5), ct));
                Assert.False(buttonPlay.Enabled);

                editor.SetAsset(sound4);
                Assert.Equal(2, stopCount);
                release.Set();

                WaitWithDoEvents(playTask, TimeSpan.FromSeconds(5));
                Assert.Null(reportedError);
                Assert.True(buttonPlay.Enabled);
            }

            // Current playback error is reported and buttonPlay is re-enabled.
            {
                Exception reportedError = null;
                Task playTask = editor.PlaySoundSnapshotAsync(
                    (_, _) => Task.FromException(new InvalidOperationException("current playback error")),
                    ex => reportedError = ex);

                WaitWithDoEvents(playTask, TimeSpan.FromSeconds(5));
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
            using (var release = new ManualResetEventSlim(false))
            {
                Exception reportedError = null;
                var task = editor.RunImportSoundAsync(
                    originalArchive,
                    "sample.wav",
                    async (progress, _) =>
                    {
                        started.Set();
                        await Task.Run(() => release.Wait(TimeSpan.FromSeconds(5), ct), ct).ConfigureAwait(false);
                        progress?.Report(OperationProgress.Indeterminate("stale encode status"));
                        return [9, 8, 7, 6];
                    },
                    ex => reportedError = ex);

                Assert.True(started.Wait(TimeSpan.FromSeconds(5), ct));
                Assert.False(lengthLabel.Visible);
                Assert.False(sizeLabel.Visible);

                archiveEditor.archive = replacementArchive;
                release.Set();

                AsyncProgressResult<byte[]> result = WaitWithDoEvents(task, TimeSpan.FromSeconds(5));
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
            using (var release = new ManualResetEventSlim(false))
            {
                Exception reportedError = null;
                var task = editor.RunImportSoundAsync(
                    replacementArchive,
                    "sample2.wav",
                    async (_, _) =>
                    {
                        started.Set();
                        await Task.Run(() => release.Wait(TimeSpan.FromSeconds(5), ct), ct).ConfigureAwait(false);
                        throw new InvalidDataException("stale encode failure");
                    },
                    ex => reportedError = ex);

                Assert.True(started.Wait(TimeSpan.FromSeconds(5), ct));
                editor.SetAsset(replacementSound);
                release.Set();

                AsyncProgressResult<byte[]> result = WaitWithDoEvents(task, TimeSpan.FromSeconds(5));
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

                // 2b. SetupForWire Export: SetAssetHost during save dialog -> snapshot captures post-dialog replacement host (wire3).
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
                Assert.True(exportResult.Succeeded);
                Assert.Null(exportError);
                Assert.NotNull(capturedSnapshot);
                var exportedVertex = Assert.Single(capturedSnapshot.Vertices);
                Assert.Equal(new Vector3(7f, 8f, 9f), exportedVertex);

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
