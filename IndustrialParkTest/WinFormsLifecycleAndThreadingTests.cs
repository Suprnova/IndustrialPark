using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using IndustrialPark.Undo;
using SharpDX;
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xunit;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public class WinFormsLifecycleAndThreadingTests
{
    [Fact]
    public void ArchiveEditor_CloseHides_AndCloseArchiveEditorDisposesAndDetachesHistoryManager()
    {
        RunOnSta(() =>
        {
            var previousUndoBuffer = Program.UndoBuffer;
            var previousArchiveManager = Program.ArchiveManager;
            var previousMainForm = Program.MainForm;
            try
            {
                Program.UndoBuffer = new UndoBuffer();
                Program.ArchiveManager = new ArchiveEditorManager();
                Program.MainForm = null;

                var editor = new ArchiveEditor(null, null)
                {
                    archive = new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.Now, "lifecycle_test", false, false, false),
                };

                try
                {
                    var historyField = typeof(ArchiveEditor).GetField("historyManager", BindingFlags.Instance | BindingFlags.NonPublic);
                    Assert.NotNull(historyField);

                    var historyManager = new AssetHistoryManager(editor.archive);
                    historyField.SetValue(editor, historyManager);

                    var actionAddedField = typeof(UndoBuffer).GetField("ActionAdded", BindingFlags.Instance | BindingFlags.NonPublic);
                    Assert.NotNull(actionAddedField);
                    var subscribersBefore = (Delegate)actionAddedField.GetValue(Program.UndoBuffer);
                    Assert.NotNull(subscribersBefore);
                    Assert.Contains(subscribersBefore.GetInvocationList(), d => ReferenceEquals(d.Target, historyManager));

                    // Standard Close() should cancel and hide rather than dispose.
                    editor.Show();
                    editor.Close();
                    Assert.False(editor.IsDisposed);
                    Assert.False(editor.Visible);

                    // CloseArchiveEditor() should dispose both the history manager and the form.
                    editor.CloseArchiveEditor();
                    Assert.True(editor.IsDisposed);
                    Assert.Null(historyField.GetValue(editor));

                    var subscribersAfter = (Delegate)actionAddedField.GetValue(Program.UndoBuffer);
                    if (subscribersAfter != null)
                        Assert.DoesNotContain(subscribersAfter.GetInvocationList(), d => ReferenceEquals(d.Target, historyManager));
                }
                finally
                {
                    if (!editor.IsDisposed)
                        editor.Dispose();
                }
            }
            finally
            {
                Program.UndoBuffer = previousUndoBuffer;
                Program.ArchiveManager = previousArchiveManager;
                Program.MainForm = previousMainForm;
            }
        });
    }

    [Fact]
    public void ArchiveEditor_UnsubscribeFromSelectedAssetsCollectionChanged_DetachesHandler()
    {
        RunOnSta(() =>
        {
            using var editor = new ArchiveEditor(null, null);
            int calls = 0;
            Action handler = () => calls++;

            editor.SubscribeToSelectedAssetsCollectionChanged(handler);
            editor.UnsubscribeFromSelectedAssetsCollectionChanged(handler);

            var selectionManagerField = typeof(ArchiveEditor).GetField("selectionManager", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(selectionManagerField);
            var selectionManager = (AssetSelectionManager)selectionManagerField.GetValue(editor);
            Assert.NotNull(selectionManager);

            var asset = new AssetSIMP("trig_unsub_test", Vector3.Zero, AssetTemplate.Simple_Object);
            selectionManager.SetSelected([AssetHost.FromLegacy(asset, Platform.GameCube, asset.alignment)]);

            Assert.Equal(0, calls);
        });
    }

    [Fact]
    public void AssetEditorManager_OpenMultiAssetEditor_RemovesEditorWhenClosed()
    {
        RunOnSta(() =>
        {
            var previousMainForm = Program.MainForm;
            var previousArchiveManager = Program.ArchiveManager;
            try
            {
                Program.MainForm = null;
                Program.ArchiveManager = new ArchiveEditorManager();
                var manager = new AssetEditorManager();
                var multiEditorsField = typeof(AssetEditorManager).GetField("multiInternalEditors", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.NotNull(multiEditorsField);
                var multiEditors = (List<InternalMultiAssetEditor>)multiEditorsField.GetValue(manager);
                Assert.NotNull(multiEditors);

                var asset1 = new AssetSIMP("trig_multi_1", Vector3.Zero, AssetTemplate.Simple_Object);
                var asset2 = new AssetSIMP("trig_multi_2", new Vector3(1f, 0f, 0f), AssetTemplate.Simple_Object);

                manager.OpenMultiAssetEditor([asset1, asset2], null);
                Assert.Single(multiEditors);

                var editor = multiEditors[0];
                editor.Close();
                Application.DoEvents();

                Assert.Empty(multiEditors);
                Assert.True(editor.IsDisposed);

                // Re-open and close via CloseEditor(Asset) to verify safe removal while FormClosed runs.
                manager.OpenMultiAssetEditor([asset1, asset2], null);
                Assert.Single(multiEditors);
                var secondEditor = multiEditors[0];

                manager.CloseEditor(asset1);
                Application.DoEvents();

                Assert.Empty(multiEditors);
                Assert.True(secondEditor.IsDisposed);
            }
            finally
            {
                Program.MainForm = previousMainForm;
                Program.ArchiveManager = previousArchiveManager;
            }
        });
    }

    [Fact]
    public void ViewConfig_RapidShowAndHide_DoesNotDeadlock_AndUnsubscribesCameraOnDispose()
    {
        RunOnSta(() =>
        {
            var previousRenderer = Program.Renderer;
            var previousMainForm = Program.MainForm;
            try
            {
                var renderer = new SharpRenderer();
                renderer.Camera = new SharpCamera();
                renderer.Camera.Reset();
                Program.Renderer = renderer;
                Program.MainForm = null;

                var cameraChangedField = typeof(SharpCamera).GetField("CameraChangedEvent", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.NotNull(cameraChangedField);

                ViewConfig viewConfig = new ViewConfig();
                try
                {
                    var delegatesBefore = (Delegate)cameraChangedField.GetValue(renderer.Camera);
                    Assert.NotNull(delegatesBefore);
                    Assert.Contains(delegatesBefore.GetInvocationList(), d => ReferenceEquals(d.Target, viewConfig));

                    for (int i = 0; i < 20; i++)
                    {
                        viewConfig.Show();
                        renderer.Camera.SetPosition(new Vector3(i, i * 2, i * 3));
                        renderer.Camera.Yaw = i;
                        Application.DoEvents();
                        viewConfig.Hide();
                        Application.DoEvents();
                    }

                    // Clicking X / calling Close() should hide without disposing the singleton form.
                    viewConfig.Show();
                    viewConfig.Close();
                    Assert.False(viewConfig.IsDisposed);
                    Assert.False(viewConfig.Visible);
                }
                finally
                {
                    viewConfig.Dispose();
                }

                Assert.True(viewConfig.IsDisposed);
                var delegatesAfter = (Delegate)cameraChangedField.GetValue(renderer.Camera);
                if (delegatesAfter != null)
                    Assert.DoesNotContain(delegatesAfter.GetInvocationList(), d => ReferenceEquals(d.Target, viewConfig));
            }
            finally
            {
                Program.Renderer = previousRenderer;
                Program.MainForm = previousMainForm;
            }
        }, TimeSpan.FromSeconds(15));
    }

    [Fact]
    public void BuildISO_WatcherReusedOnSameDirectory_AndDisposedOnSwitchAndFormDispose()
    {
        RunOnSta(() =>
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "IndustrialPark_BuildIsoTest_" + Guid.NewGuid().ToString("N"));
            string dirA = Path.Combine(tempRoot, "DirA");
            string dirB = Path.Combine(tempRoot, "DirB");
            Directory.CreateDirectory(dirA);
            Directory.CreateDirectory(dirB);
            File.WriteAllText(Path.Combine(dirA, "sample.txt"), "hello");
            File.WriteAllText(Path.Combine(dirB, "other.txt"), "world");

            var previousRecentDirs = BuildISO.recentGameDirPaths;
            var previousBuildIso = Program.BuildISO;
            try
            {
                var watcherField = typeof(BuildISO).GetField("fileSystemWatcher", BindingFlags.Instance | BindingFlags.NonPublic);
                var gameDirBoxField = typeof(BuildISO).GetField("gameDirBox", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.NotNull(watcherField);
                Assert.NotNull(gameDirBoxField);

                FileSystemWatcher watcher1;
                FileSystemWatcher watcher2;

                using (var buildIso = new BuildISO())
                {
                    buildIso.Show();
                    var gameDirBox = (ComboBox)gameDirBoxField.GetValue(buildIso);
                    Assert.NotNull(gameDirBox);

                    gameDirBox.Text = dirA;
                    buildIso.CreateDirectoryNodeTree(dirA);
                    watcher1 = (FileSystemWatcher)watcherField.GetValue(buildIso);
                    Assert.NotNull(watcher1);

                    // Refreshing the same directory should keep the existing FileSystemWatcher.
                    buildIso.CreateDirectoryNodeTree(dirA);
                    var watcherAfterRefresh = (FileSystemWatcher)watcherField.GetValue(buildIso);
                    Assert.Same(watcher1, watcherAfterRefresh);

                    // Switching to a different directory should dispose the old watcher and create a new one.
                    gameDirBox.Text = dirB;
                    buildIso.CreateDirectoryNodeTree(dirB);
                    watcher2 = (FileSystemWatcher)watcherField.GetValue(buildIso);
                    Assert.NotNull(watcher2);
                    Assert.NotSame(watcher1, watcher2);
                    Assert.Throws<ObjectDisposedException>(() => watcher1.EnableRaisingEvents = true);
                }

                // Disposing the form should dispose the active watcher.
                Assert.Throws<ObjectDisposedException>(() => watcher2.EnableRaisingEvents = true);
            }
            finally
            {
                BuildISO.recentGameDirPaths = previousRecentDirs;
                Program.BuildISO = previousBuildIso;
                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, recursive: true);
            }
        });
    }

    [Fact]
    public void ArchiveEditor_BeginTransactionScope_OnException_ClosesUndoBufferTransaction()
    {
        RunOnSta(() =>
        {
            using var editor = new ArchiveEditor(null, null);
            editor.TransactionBegin += () => Program.UndoBuffer.BeginTransaction(editor);
            editor.TransactionEnd += () => Program.UndoBuffer.EndTransaction(editor);

            var activeTransactionsField = typeof(UndoBuffer).GetField(
                "currentArchiveTransactions",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(activeTransactionsField);

            Assert.Throws<InvalidOperationException>((Action)(() =>
            {
                using (editor.BeginTransactionScope())
                {
                    var activeDuring = (Dictionary<ArchiveEditor, List<IReversibleAction>>)activeTransactionsField.GetValue(Program.UndoBuffer);
                    Assert.NotNull(activeDuring);
                    Assert.True(activeDuring.ContainsKey(editor));
                    throw new InvalidOperationException("simulated mutation failure");
                }
            }));

            var activeAfter = (Dictionary<ArchiveEditor, List<IReversibleAction>>)activeTransactionsField.GetValue(Program.UndoBuffer);
            Assert.NotNull(activeAfter);
            Assert.False(activeAfter.ContainsKey(editor));

            // Subsequent transaction must still open and close cleanly.
            using (editor.BeginTransactionScope())
            {
                Assert.True(activeAfter.ContainsKey(editor));
            }

            Assert.False(activeAfter.ContainsKey(editor));
        });
    }

    [Fact]
    public async Task ImportHipContainersAsync_LoadsOnWorkerThread_AndAppliesMutationsOnUiThread()
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            using var queue = new System.Collections.Concurrent.BlockingCollection<(SendOrPostCallback Callback, object State)>();
            var syncContext = new TestSingleThreadSynchronizationContext(queue);
            SynchronizationContext.SetSynchronizationContext(syncContext);

            int uiThreadId = Environment.CurrentManagedThreadId;
            int loadThreadId = -1;
            int beginTxThreadId = -1;
            int applyThreadId = -1;
            int hostAddedThreadId = -1;
            int endTxThreadId = -1;
            int beginCount = 0;
            int endCount = 0;

            async Task RunTestAsync()
            {
                var targetArchive = new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.Now, "import_hip_ui_thread_test", false, false, false);
                try
                {
                    targetArchive.Subscriber.SubscribeToHostAdded(_ => hostAddedThreadId = Environment.CurrentManagedThreadId);

                    var sourceRecord = new AssetRecord
                    {
                        AssetID = AssetRecord.BKDRHash("imported_marker"),
                        AssetKind = new AssetKind(AssetType.RawImage),
                        AssetName = "imported_marker",
                        Data = [1, 2, 3],
                        Game = GameVersion.BFBB,
                        Platform = Platform.GameCube,
                    };

                    await ArchiveEditorLayerAndImportHelper.ImportHipContainersAsync(
                        ["sample.hip"],
                        _ =>
                        {
                            loadThreadId = Environment.CurrentManagedThreadId;
                            return new ArchiveContainer(
                                GameVersion.BFBB,
                                Platform.GameCube,
                                new ArchivePackageMetadata(),
                                [sourceRecord],
                                [new ArchiveLayerEntry { Type = LayerType.Default, AssetIds = [sourceRecord.AssetID] }]);
                        },
                        () => new TransactionScope(
                            () =>
                            {
                                beginCount++;
                                beginTxThreadId = Environment.CurrentManagedThreadId;
                            },
                            () =>
                            {
                                endCount++;
                                endTxThreadId = Environment.CurrentManagedThreadId;
                            }),
                        container =>
                        {
                            applyThreadId = Environment.CurrentManagedThreadId;
                            targetArchive.Transformer.ImportHip(container, forceOverwrite: true);
                        });

                    Assert.NotEqual(-1, loadThreadId);
                    Assert.NotEqual(uiThreadId, loadThreadId);
                    Assert.Equal(uiThreadId, beginTxThreadId);
                    Assert.Equal(uiThreadId, applyThreadId);
                    Assert.Equal(uiThreadId, hostAddedThreadId);
                    Assert.Equal(uiThreadId, endTxThreadId);
                    Assert.Equal(1, beginCount);
                    Assert.Equal(1, endCount);
                    Assert.True(targetArchive.ContainsAsset(sourceRecord.AssetID));
                }
                finally
                {
                    targetArchive.Dispose();
                }
            }

            Task testTask;
            try
            {
                testTask = RunTestAsync();
            }
            catch (Exception ex)
            {
                completion.TrySetException(ex);
                return;
            }

            testTask.ContinueWith(
                t =>
                {
                    syncContext.Complete();
                    if (t.IsFaulted)
                        completion.TrySetException(t.Exception!.InnerExceptions);
                    else if (t.IsCanceled)
                        completion.TrySetCanceled();
                    else
                        completion.TrySetResult();
                },
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);

            foreach (var (callback, state) in queue.GetConsumingEnumerable())
                callback(state);
        })
        {
            IsBackground = true,
            Name = "ImportHipContainersTestUiThread"
        };

        thread.Start();
        await completion.Task.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
    }

    private sealed class TestSingleThreadSynchronizationContext(
        System.Collections.Concurrent.BlockingCollection<(SendOrPostCallback Callback, object State)> queue)
        : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object state)
        {
            try
            {
                queue.Add((d, state));
            }
            catch (InvalidOperationException)
            {
            }
        }

        public void Complete()
        {
            try
            {
                queue.CompleteAdding();
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    [Theory]
    [InlineData(false, false, false, false, PropertyGridRefreshAction.Skip)]
    [InlineData(false, false, false, true, PropertyGridRefreshAction.Skip)]
    [InlineData(false, false, true, false, PropertyGridRefreshAction.RefreshDirect)]
    [InlineData(false, false, true, true, PropertyGridRefreshAction.InvokeOnUiThread)]
    [InlineData(false, true, false, false, PropertyGridRefreshAction.Skip)]
    [InlineData(false, true, false, true, PropertyGridRefreshAction.Skip)]
    [InlineData(false, true, true, false, PropertyGridRefreshAction.Skip)]
    [InlineData(false, true, true, true, PropertyGridRefreshAction.Skip)]
    [InlineData(true, false, false, false, PropertyGridRefreshAction.Skip)]
    [InlineData(true, false, false, true, PropertyGridRefreshAction.Skip)]
    [InlineData(true, false, true, false, PropertyGridRefreshAction.Skip)]
    [InlineData(true, false, true, true, PropertyGridRefreshAction.Skip)]
    [InlineData(true, true, false, false, PropertyGridRefreshAction.Skip)]
    [InlineData(true, true, false, true, PropertyGridRefreshAction.Skip)]
    [InlineData(true, true, true, false, PropertyGridRefreshAction.Skip)]
    [InlineData(true, true, true, true, PropertyGridRefreshAction.Skip)]
    public void InternalModelEditor_EvaluateRefreshAction_CoversAllLifecycleAndThreadingCombinations(
        bool isDisposed,
        bool disposing,
        bool isHandleCreated,
        bool invokeRequired,
        PropertyGridRefreshAction expected)
    {
        var actual = InternalModelEditor.EvaluateRefreshAction(isDisposed, disposing, isHandleCreated, invokeRequired);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void InternalFlyEditor_ForceClose_StopsPlaybackAndCloses_AndNoOpsWhenAlreadyDisposed()
    {
        RunOnSta(() =>
        {
            var fly = new EvilHop.Assets.FlyAsset { Id = new AssetId(0x12345678u), Name = "fly_force_close" };
            var host = AssetHost.FromEvilHop(fly, GameVersion.BFBB, Platform.GameCube);
            var editor = new InternalFlyEditor(host, null);
            try
            {
                editor.Show();

                editor.SetSessionState(playing: true, recording: false);

                // Standard user Close() while playing should cancel and keep the editor open.
                editor.Close();
                Assert.False(editor.IsDisposed);
                Assert.True(editor.IsPlaying);

                // ForceClose() should stop playback and close/dispose the editor.
                editor.ForceClose();
                Application.DoEvents();
                Assert.True(editor.IsDisposed);
                Assert.False(editor.IsPlaying);

                // Calling ForceClose() again on an already-disposed editor must no-op without throwing.
                editor.ForceClose();
            }
            finally
            {
                if (!editor.IsDisposed)
                    editor.Dispose();
            }
        });
    }

    [Theory]
    [InlineData(false, false, false, false, false, false, UiMarshalAction.RunDirect)]
    [InlineData(false, false, false, false, false, true, UiMarshalAction.Skip)]
    [InlineData(false, false, false, true, false, false, UiMarshalAction.Skip)]
    [InlineData(false, false, true, false, false, false, UiMarshalAction.RunDirect)]
    [InlineData(false, false, true, false, false, true, UiMarshalAction.RunDirect)]
    [InlineData(false, false, true, true, false, false, UiMarshalAction.InvokeOnUiThread)]
    [InlineData(false, false, true, true, false, true, UiMarshalAction.InvokeOnUiThread)]
    [InlineData(false, false, true, false, true, false, UiMarshalAction.Skip)]
    [InlineData(false, false, true, true, true, false, UiMarshalAction.Skip)]
    [InlineData(false, true, true, false, false, false, UiMarshalAction.Skip)]
    [InlineData(false, true, true, true, false, false, UiMarshalAction.Skip)]
    [InlineData(true, false, true, false, false, false, UiMarshalAction.Skip)]
    [InlineData(true, false, true, true, false, false, UiMarshalAction.Skip)]
    public void UiThreadMarshaler_Evaluate_CoversLifecycleHandleThreadingAndCancellationStates(
        bool isDisposed,
        bool disposing,
        bool isHandleCreated,
        bool invokeRequired,
        bool isCanceled,
        bool requireHandleForDirect,
        UiMarshalAction expected)
    {
        var actual = UiThreadMarshaler.Evaluate(
            isDisposed,
            disposing,
            isHandleCreated,
            invokeRequired,
            isCanceled,
            requireHandleForDirect);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void UiThreadMarshaler_PostAndInvokeOrDefault_HandleNullInputsAndCancellation()
    {
        var ct = TestContext.Current.CancellationToken;
        bool invoked = false;
        Assert.False(UiThreadMarshaler.Post(null, () => invoked = true, ct));
        Assert.False(invoked);

        Assert.Equal(42, UiThreadMarshaler.InvokeOrDefault(null, () => 99, ct, defaultValue: 42));
        Assert.Null(UiThreadMarshaler.InvokeOrDefault<GameVersion?>(null, () => GameVersion.BFBB, ct));

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.False(UiThreadMarshaler.Post(null, () => invoked = true, cts.Token));
        Assert.Null(UiThreadMarshaler.InvokeOrDefault<GameVersion?>(null, () => GameVersion.BFBB, cts.Token));
    }

    [Fact]
    public async Task EditorLifecycleHelper_CancelledClosePreservesResources_ConfirmedCloseIsIdempotent()
    {
        var lifecycle = new EditorLifecycleHelper();
        var runner = lifecycle.Track(new AsyncOperationRunner());
        var coordinator = lifecycle.Track(new AsyncProgressCoordinator(sharedRunner: runner));
        var trackedDisposable = lifecycle.Track(new CountingDisposable());
        int callbackCount = 0;
        lifecycle.OnConfirmedClose(() => callbackCount++);

        // Cancelled close must keep everything alive and usable.
        Assert.False(lifecycle.CompleteClose(cancelled: true));
        Assert.False(lifecycle.IsClosed);
        Assert.Equal(0, trackedDisposable.DisposeCount);
        Assert.Equal(0, callbackCount);

        var preCloseResult = await coordinator.RunAsync(
            "Still usable after cancelled close",
            (_, _) => Task.FromResult(123),
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(preCloseResult.Succeeded);
        Assert.Equal(123, preCloseResult.Value);

        // Confirmed close runs callbacks, cancels/disposes tracked runners and disposables once.
        Assert.True(lifecycle.CompleteClose(cancelled: false));
        Assert.True(lifecycle.IsClosed);
        Assert.Equal(1, trackedDisposable.DisposeCount);
        Assert.Equal(1, callbackCount);

        // Second confirmed close and Dispose() are idempotent no-ops.
        Assert.False(lifecycle.CompleteClose(cancelled: false));
        lifecycle.Dispose();
        Assert.Equal(1, trackedDisposable.DisposeCount);
        Assert.Equal(1, callbackCount);

        // Disposed coordinator returns unexecuted without throwing; low-level runner still throws ObjectDisposedException.
        bool postCloseWorkInvoked = false;
        AsyncProgressResult<bool> postCloseResult = await coordinator.RunAsync(
            "After close",
            (_, _) =>
            {
                postCloseWorkInvoked = true;
                return Task.CompletedTask;
            },
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(postCloseResult.Executed);
        Assert.False(postCloseResult.Canceled);
        Assert.Null(postCloseResult.Error);
        Assert.False(postCloseWorkInvoked);

        await Assert.ThrowsAsync<ObjectDisposedException>(() =>
            runner.RunAsync((_, _) => Task.CompletedTask, cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public void InternalAssetEditor_ParseWireframeObj_DoesNotMutateLiveAssetsUntilApplyParsedWireframe()
    {
        var evilWire = new EvilHop.Assets.WireframeAsset
        {
            Id = new AssetId(0x88000001u),
            Name = "LIVE_EVIL_WIRE"
        };
        evilWire.Vertices.Add(new NumVector3(10f, 20f, 30f));
        evilWire.Lines.Add(new EvilHop.Assets.WireframeAsset.Line(0, 0));
        var evilHost = AssetHost.FromEvilHop(evilWire, GameVersion.BFBB, Platform.GameCube);

        string tempPath = Path.Combine(Path.GetTempPath(), $"wire_parse_apply_{Guid.NewGuid():N}.obj");
        try
        {
            File.WriteAllText(tempPath, "v 1 2 3\nv 4 5 6\nv 7 8 9\nl 1 2 3\n");

            ParsedWireframeObj parsed = InternalAssetEditor.ParseWireframeObj(tempPath);

            Assert.Equal(3, parsed.Vertices.Count);
            Assert.Equal(2, parsed.Edges.Count);
            Assert.Equal(new NumVector3(4f, 5f, 6f), parsed.Vertices[1]);

            // Parsing must NOT have mutated the live asset.
            Assert.Single(evilWire.Vertices);
            Assert.Equal(new NumVector3(10f, 20f, 30f), evilWire.Vertices[0]);
            Assert.Single(evilWire.Lines);

            // Applying on the UI thread updates the EvilHop host.
            InternalAssetEditor.ApplyParsedWireframe(evilHost, parsed);
            Assert.Equal(3, evilWire.Vertices.Count);
            Assert.Equal(new NumVector3(7f, 8f, 9f), evilWire.Vertices[2]);
            Assert.Equal(2, evilWire.Lines.Count);
            Assert.Equal((ushort)1, evilWire.Lines[1].Start);
            Assert.Equal((ushort)2, evilWire.Lines[1].End);
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }
    }

    [Fact]
    public void JSPService_BuildJSPInfoData_ReturnsNullForEmptyInputs()
    {
        Assert.Null(JSPService.BuildJSPInfoData(GameVersion.BFBB, Platform.GameCube, null));
        Assert.Null(JSPService.BuildJSPInfoData(GameVersion.BFBB, Platform.GameCube, Array.Empty<AssetJSP>()));
    }

    private sealed class CountingDisposable : IDisposable
    {
        public int DisposeCount { get; private set; }
        public void Dispose() => DisposeCount++;
    }

    private static void RunOnSta(Action action, TimeSpan? timeout = null)
    {
        Exception failure = null;
        var thread = new Thread(() =>
        {
            // Prevent WinForms from showing a modal ThreadExceptionDialog in headless CI
            // when a WndProc or Application.DoEvents callback throws.
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException, threadScope: true);

            var previousArchiveManager = Program.ArchiveManager;
            var previousNameRepository = Program.NameRepository;
            var previousUndoBuffer = Program.UndoBuffer;
            try
            {
                Program.ArchiveManager = new ArchiveEditorManager();
                Program.NameRepository = new NameRepository();
                Program.UndoBuffer = new UndoBuffer();
                action();
            }
            catch (Exception exception) { failure = exception; }
            finally
            {
                Program.ArchiveManager = previousArchiveManager;
                Program.NameRepository = previousNameRepository;
                Program.UndoBuffer = previousUndoBuffer;
            }
        });
        thread.IsBackground = true;
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(timeout ?? TimeSpan.FromSeconds(30)), "WinForms lifecycle/threading test did not complete within timeout.");
        if (failure != null)
            ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
