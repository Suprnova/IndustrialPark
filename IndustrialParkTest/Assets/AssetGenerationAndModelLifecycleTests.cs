using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using IndustrialPark.Undo;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xunit;
using IndustrialPark.AssetEditors;

namespace IndustrialParkTest.Assets;

public class AssetGenerationGuardTests
{
    private sealed class CountingDisposable : IDisposable
    {
        public int DisposeCount { get; private set; }
        public void Dispose() => DisposeCount++;
    }

    [Fact]
    public async Task EditorLifecycleHelper_CancelActiveOperations_CancelsWithoutDisposingOrClosing()
    {
        var ct = TestContext.Current.CancellationToken;
        var lifecycle = new EditorLifecycleHelper();
        var standaloneRunner = lifecycle.Track(new AsyncOperationRunner());
        var coordinator = lifecycle.Track(new AsyncProgressCoordinator());
        var ownedResource = lifecycle.Track(new CountingDisposable());
        int closeCallbacks = 0;
        lifecycle.OnConfirmedClose(() => closeCallbacks++);

        using var runnerStarted = new ManualResetEventSlim(false);
        using var coordinatorStarted = new ManualResetEventSlim(false);

        var runnerTask = standaloneRunner.RunAsync(
            async (_, token) =>
            {
                runnerStarted.Set();
                await Task.Delay(Timeout.InfiniteTimeSpan, token).ConfigureAwait(false);
            },
            cancellationToken: ct);

        var coordinatorTask = coordinator.RunAsync(
            "Active Operation",
            async (_, token) =>
            {
                coordinatorStarted.Set();
                await Task.Delay(Timeout.InfiniteTimeSpan, token).ConfigureAwait(false);
                return 42;
            },
            cancellationToken: ct);

        Assert.True(runnerStarted.Wait(TimeSpan.FromSeconds(5), ct));
        Assert.True(coordinatorStarted.Wait(TimeSpan.FromSeconds(5), ct));

        lifecycle.CancelActiveOperations();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runnerTask);
        AsyncProgressResult<int> canceledResult = await coordinatorTask;
        Assert.True(canceledResult.Executed);
        Assert.True(canceledResult.Canceled);

        // Non-destructive: lifecycle stays open, resources stay alive, and runners remain usable.
        Assert.False(lifecycle.IsClosed);
        Assert.Equal(0, ownedResource.DisposeCount);
        Assert.Equal(0, closeCallbacks);

        int afterCancelRunner = await standaloneRunner.RunAsync(
            (_, _) => Task.FromResult(7),
            cancellationToken: ct);
        Assert.Equal(7, afterCancelRunner);

        AsyncProgressResult<int> afterCancelCoordinator = await coordinator.RunAsync(
            "Post-Cancel Operation",
            (_, _) => Task.FromResult(99),
            cancellationToken: ct);
        Assert.True(afterCancelCoordinator.Succeeded);
        Assert.Equal(99, afterCancelCoordinator.Value);

        // Confirmed close disposes everything, and subsequent CancelActiveOperations is a safe no-op.
        Assert.True(lifecycle.CompleteClose(cancelled: false));
        Assert.True(lifecycle.IsClosed);
        Assert.Equal(1, ownedResource.DisposeCount);
        Assert.Equal(1, closeCallbacks);
        Assert.Null(Record.Exception((Action)(() => lifecycle.CancelActiveOperations())));
    }

    [Fact]
    public async Task RunGuardedModelImportAsync_RejectsStaleImportAndErrorWhenCanApplyIsFalse()
    {
        bool busy = false;
        using var coordinator = new AsyncProgressCoordinator(isExternalBusy: () => busy);
        bool canApply = true;
        byte[] applied = null;
        Exception reportedError = null;

        // 1. Asset swapped during acquireModelAsync -> canApply becomes false -> discard bytes, clear busy.
        bool staleResult = await ModelExportAndCollisionCoordinator.RunGuardedModelImportAsync(
            isBusy: () => coordinator.IsRunning,
            setBusy: state => busy = state,
            acquireModelAsync: () =>
            {
                canApply = false;
                return Task.FromResult<byte[]>([0xDE, 0xAD]);
            },
            applyModel: bytes => applied = bytes,
            onError: ex => reportedError = ex,
            isDisposed: () => false,
            canApply: () => canApply);

        Assert.False(staleResult);
        Assert.Null(applied);
        Assert.Null(reportedError);
        Assert.False(busy);
        Assert.False(coordinator.IsRunning);

        // 2. Exception after asset swap -> canApply is false -> suppress onError, clear busy.
        bool staleErrorResult = await ModelExportAndCollisionCoordinator.RunGuardedModelImportAsync(
            isBusy: () => coordinator.IsRunning,
            setBusy: state => busy = state,
            acquireModelAsync: () => Task.FromException<byte[]>(new IOException("Stale import failure")),
            applyModel: bytes => applied = bytes,
            onError: ex => reportedError = ex,
            isDisposed: () => false,
            canApply: () => false);

        Assert.False(staleErrorResult);
        Assert.Null(applied);
        Assert.Null(reportedError);
        Assert.False(busy);

        // 3. Current asset -> canApply is true -> applies model normally.
        canApply = true;
        bool currentResult = await ModelExportAndCollisionCoordinator.RunGuardedModelImportAsync(
            isBusy: () => coordinator.IsRunning,
            setBusy: state => busy = state,
            acquireModelAsync: () => Task.FromResult<byte[]>([0x42]),
            applyModel: bytes => applied = bytes,
            onError: ex => reportedError = ex,
            isDisposed: () => false,
            canApply: () => canApply);

        Assert.True(currentResult);
        Assert.Equal(new byte[] { 0x42 }, applied);
        Assert.Null(reportedError);
        Assert.False(busy);
    }
}

[Collection("Asset reference display")]
public class ModelEditorLifecycleGuardTests
{
    private sealed class GenerationTestEditor : InternalEditor
    {
        public readonly AsyncOperationRunner Runner = new();
        public readonly AsyncProgressCoordinator Coordinator;
        public bool WasRunnerCanceledBeforeOnAssetReplaced;
        public long GenerationObservedInOnAssetReplaced = -1;
        public CancellationToken ObservedToken;

        public GenerationTestEditor(Asset asset, ArchiveEditor archiveEditor) : base(asset, archiveEditor)
        {
            Coordinator = Lifecycle.Track(new AsyncProgressCoordinator(sharedRunner: Runner));
            Lifecycle.Track(Runner);
        }

        protected override void OnAssetReplaced()
        {
            WasRunnerCanceledBeforeOnAssetReplaced = ObservedToken.IsCancellationRequested;
            GenerationObservedInOnAssetReplaced = AssetGeneration;
        }
    }

    [Fact]
    public void InternalEditor_SetAsset_IncrementsGeneration_CancelsActiveOperationsBeforeOnAssetReplaced_AndBlocksStaleCallbacks()
    {
        RunOnSta(() =>
        {
            var ct = TestContext.Current.CancellationToken;
            var initialAsset = new DynaEnemyIN2Rat("gen_test_simp", SharpDX.Vector3.Zero);
            var replacementAsset = new DynaEnemyIN2Rat("gen_test_simp", SharpDX.Vector3.Zero);

            using var archiveEditor = CreateArchiveEditor(Platform.GameCube, GameVersion.BFBB);
            using var editor = new GenerationTestEditor(initialAsset, archiveEditor);
            editor.Show();

            Assert.Equal(0L, editor.AssetGeneration);
            long gen0 = editor.AssetGeneration;
            AssetHost host0 = editor.GetAssetHost();
            Assert.True(editor.IsAssetCurrent(gen0, host0));

            using var started = new ManualResetEventSlim(false);
            bool staleCallbackApplied = false;

            var runTask = editor.Coordinator.RunAsync(
                "Background Job",
                async (_, token) =>
                {
                    editor.ObservedToken = token;
                    started.Set();
                    await Task.Delay(Timeout.InfiniteTimeSpan, token).ConfigureAwait(false);
                    return "stale";
                },
                cancellationToken: ct,
                onSuccess: value =>
                {
                    if (!editor.IsAssetCurrent(gen0, host0))
                        return;

                    staleCallbackApplied = true;
                    ((DynaEnemyIN2Rat)editor.GetAsset()).PositionX = value.Length;
                });

            Assert.True(started.Wait(TimeSpan.FromSeconds(5), ct));

            editor.SetAsset(replacementAsset);

            Assert.Equal(1L, editor.AssetGeneration);
            Assert.Equal(1L, editor.GenerationObservedInOnAssetReplaced);
            Assert.True(editor.WasRunnerCanceledBeforeOnAssetReplaced);
            Assert.False(editor.IsAssetCurrent(gen0, host0));
            Assert.True(editor.IsAssetCurrent(editor.AssetGeneration, editor.GetAssetHost()));

            AsyncProgressResult<string> result = WaitWithDoEvents(runTask, TimeSpan.FromSeconds(5));
            Assert.True(result.Canceled);
            Assert.False(staleCallbackApplied);
            Assert.Equal(0f, (float)replacementAsset.PositionX);

            // Coordinator remains usable after SetAsset.
            AsyncProgressResult<string> followUp = WaitWithDoEvents(
                editor.Coordinator.RunAsync(
                    "Follow-up Job",
                    (_, _) => Task.FromResult("fresh"),
                    cancellationToken: ct),
                TimeSpan.FromSeconds(5));
            Assert.True(followUp.Succeeded);
            Assert.Equal("fresh", followUp.Value);

            // After close, IsAssetCurrent returns false.
            long gen1 = editor.AssetGeneration;
            AssetHost host1 = editor.GetAssetHost();
            editor.Close();
            Application.DoEvents();
            Assert.False(editor.IsAssetCurrent(gen1, host1));
        });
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

    [Fact]
    public void InternalModelEditor_RWAnalyze_RefreshesOnMutationAndSwap_ClearsOnChildClose_AndClosesWithParent()
    {
        RunOnSta(() =>
        {
            byte[] twoAtomicBytes = SerializeClumpBytes(AtomicFlags.CollisionTest, AtomicFlags.Render);
            byte[] oneAtomicBytes = SerializeClumpBytes(AtomicFlags.Render);

            var model = new AssetMODL("rwanalyze_lifecycle_modl", twoAtomicBytes);
            using var archiveEditor = CreateArchiveEditor(Platform.GameCube, GameVersion.BFBB);
            archiveEditor.archive.AddNewAsset(model, archiveEditor.archive.GetOrCreateLayerOfType(LayerType.Model));

            using var editor = new InternalModelEditor(model, archiveEditor);
            editor.Show();

            var rwAnalyzeButton = GetPrivateField<Button>(editor, "buttonRWanalyze");
            rwAnalyzeButton.PerformClick();

            var firstWindow = editor.CurrentRwAnalyzeWindow;
            Assert.NotNull(firstWindow);
            Assert.False(firstWindow.IsDisposed);
            var initialClump = Assert.IsType<Clump_0010>(Assert.Single(firstWindow.Data));
            Assert.Equal(2, initialClump.atomicList.Length);

            // Mutating model atomics refreshes the tracked RWAnalyze window once the async transform completes.
            var progressCoordinator = GetPrivateField<AsyncProgressCoordinator>(editor, "progressCoordinator");
            var editAtomicsButton = GetPrivateField<Button>(editor, "buttonEditAtomics");
            editAtomicsButton.PerformClick();
            var atomicsPanel = GetPrivateField<TableLayoutPanel>(editor, "tableLayoutPanelAtomics");
            var firstCombo = atomicsPanel.Controls.OfType<ComboBox>().First();
            firstCombo.SelectedItem = AtomicFlags.Render;
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (progressCoordinator.IsRunning && DateTime.UtcNow < deadline)
            {
                Application.DoEvents();
                Thread.Sleep(5);
            }
            Application.DoEvents();

            var mutatedClump = Assert.IsType<Clump_0010>(Assert.Single(firstWindow.Data));
            Assert.Equal(AtomicFlags.Render, mutatedClump.atomicList[0].atomicStruct.flags);

            // Swapping the asset via SetAsset refreshes the same RWAnalyze window with the new sections.
            var replacement = new AssetMODL("rwanalyze_lifecycle_modl", oneAtomicBytes);
            editor.SetAsset(replacement);

            Assert.Same(firstWindow, editor.CurrentRwAnalyzeWindow);
            var replacedClump = Assert.IsType<Clump_0010>(Assert.Single(firstWindow.Data));
            Assert.Single(replacedClump.atomicList);

            // Manually closing RWAnalyze clears the tracked field on FormClosed.
            firstWindow.Close();
            Application.DoEvents();
            Assert.True(firstWindow.IsDisposed);
            Assert.Null(editor.CurrentRwAnalyzeWindow);

            // Calling SetData on a disposed RWAnalyze is a safe no-op.
            Assert.Null(Record.Exception((Action)(() => firstWindow.SetData(replacement.ModelAsRWSections))));

            // Re-opening RWAnalyze and closing the parent InternalModelEditor closes/disposes RWAnalyze cleanly.
            rwAnalyzeButton.PerformClick();
            var secondWindow = editor.CurrentRwAnalyzeWindow;
            Assert.NotNull(secondWindow);
            Assert.False(secondWindow.IsDisposed);

            editor.Close();
            Application.DoEvents();

            Assert.True(secondWindow.IsDisposed);
            Assert.Null(editor.CurrentRwAnalyzeWindow);
        });
    }

    [Fact]
    public void InternalModelEditor_NullArchiveEditorAndNullArchive_DoNotThrowAcrossConstructionAndHandlers()
    {
        RunOnSta(() =>
        {
            byte[] modelBytes = SerializeClumpBytes(AtomicFlags.Render);
            var model1 = new AssetMODL("null_archive_modl", modelBytes);
            var model2 = new AssetMODL("null_archive_modl", modelBytes);

            // Case 1: archiveEditor is null.
            using (var editor = new InternalModelEditor(model1, null))
            {
                editor.Show();
                AssertNullArchiveHandlersDoNotThrow(editor, model2, modelBytes);
            }

            // Case 2: archiveEditor is non-null, but archiveEditor.archive is null.
            using var emptyArchiveEditor = new ArchiveEditor(null, null) { archive = null };
            using (var editor = new InternalModelEditor(model1, emptyArchiveEditor))
            {
                editor.Show();
                AssertNullArchiveHandlersDoNotThrow(editor, model2, modelBytes);
            }
        });
    }

    [Fact]
    public void InternalModelEditor_And_InternalCollModelEditor_BlockMutationsWhileProgressCoordinatorIsRunning()
    {
        RunOnSta(() =>
        {
            byte[] twoAtomicBytes = SerializeClumpBytes(AtomicFlags.CollisionTest, AtomicFlags.Render);
            var model = new AssetMODL("isrunning_guard_modl", twoAtomicBytes);
            int modelChanged = 0;
            model.PropertyChanged += _ => modelChanged++;

            using var archiveEditor = CreateArchiveEditor(Platform.GameCube, GameVersion.BFBB);
            archiveEditor.archive.AddNewAsset(model, archiveEditor.archive.GetOrCreateLayerOfType(LayerType.Model));

            using (var editor = new InternalModelEditor(model, archiveEditor))
            {
                editor.Show();

                // Open atomics panel while idle so ComboBox exists.
                GetPrivateField<Button>(editor, "buttonEditAtomics").PerformClick();
                var atomicsPanel = GetPrivateField<TableLayoutPanel>(editor, "tableLayoutPanelAtomics");
                var combo = atomicsPanel.Controls.OfType<ComboBox>().First();

                // Simulate active async operation via modelImportInProgress (wired into progressCoordinator.IsRunning).
                SetPrivateField(editor, "modelImportInProgress", true);
                var progressCoordinator = GetPrivateField<AsyncProgressCoordinator>(editor, "progressCoordinator");
                Assert.True(progressCoordinator.IsRunning);

                // 1. CreateComboBox SelectedIndexChanged must return early without mutating asset.
                combo.SelectedItem = AtomicFlags.Render;
                Assert.Equal(AtomicFlags.CollisionTest, model.AtomicFlags[0]);
                Assert.Equal(AtomicFlags.CollisionTest, combo.SelectedItem);
                Assert.False(combo.IsDisposed);
                Assert.Equal(0, modelChanged);

                // 2. buttonMaterialEditor_Click must return early without opening modal dialog or mutating asset.
                InvokePrivateMethod(editor, "buttonMaterialEditor_Click", editor, EventArgs.Empty);
                Assert.Equal(0, modelChanged);

                // 3. removeCollPlgButton_Click must return early without mutating asset.
                InvokePrivateMethod(editor, "removeCollPlgButton_Click", editor, EventArgs.Empty);
                Assert.Equal(0, modelChanged);

                SetPrivateField(editor, "modelImportInProgress", false);
                Assert.False(progressCoordinator.IsRunning);
            }

            // 4. InternalCollModelEditor.removeCollTreeButton_Click must return early while progressCoordinator.IsRunning.
            var collModel = new AssetMODL("isrunning_guard_coll", twoAtomicBytes);
            int collChanged = 0;
            collModel.PropertyChanged += _ => collChanged++;

            using (var collEditor = new InternalCollModelEditor(collModel, archiveEditor))
            {
                collEditor.Show();
                var collCoordinator = GetPrivateField<AsyncProgressCoordinator>(collEditor, "progressCoordinator");
                var activeGateField = typeof(AsyncProgressCoordinator).GetField("activeGate", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.NotNull(activeGateField);

                activeGateField.SetValue(collCoordinator, 1);
                try
                {
                    Assert.True(collCoordinator.IsRunning);
                    InvokePrivateMethod(collEditor, "removeCollTreeButton_Click", collEditor, EventArgs.Empty);
                    Assert.Equal(0, collChanged);
                }
                finally
                {
                    activeGateField.SetValue(collCoordinator, 0);
                }
            }
        });
    }

    private static void AssertNullArchiveHandlersDoNotThrow(InternalModelEditor editor, AssetMODL replacement, byte[] modelBytes)
    {
        Assert.Null(Record.Exception((Action)(() => editor.SetAsset(replacement))));
        Assert.False(editor.ApplyImportedCollisionBytes(modelBytes));

        Assert.Null(Record.Exception((Action)(() => InvokePrivateMethod(editor, "buttonCreatePipeInfo_Click", editor, EventArgs.Empty))));
        Assert.Null(Record.Exception((Action)(() => InvokePrivateMethod(editor, "buttonDeletePipeInfo_Click", editor, EventArgs.Empty))));
        Assert.Null(Record.Exception((Action)(() => InvokePrivateMethod(editor, "buttonCreateLevelOfDetail_Click", editor, EventArgs.Empty))));
        Assert.Null(Record.Exception((Action)(() => InvokePrivateMethod(editor, "buttonCreateCollision_Click", editor, EventArgs.Empty))));
        Assert.Null(Record.Exception((Action)(() => InvokePrivateMethod(editor, "buttonCreateShadow_Click", editor, EventArgs.Empty))));
        Assert.Null(Record.Exception((Action)(() => InvokePrivateMethod(editor, "buttonEditHeader_Click", editor, EventArgs.Empty))));
        Assert.Null(Record.Exception((Action)(() => InvokePrivateMethod(editor, "buttonImport_Click", editor, EventArgs.Empty))));
        Assert.Null(Record.Exception((Action)(() => InvokePrivateMethod(editor, "buttonImportColl_Click", editor, EventArgs.Empty))));
    }

    private static ArchiveEditor CreateArchiveEditor(Platform platform, GameVersion game) =>
        new(null, null)
        {
            archive = new Archive(platform, game, DateTime.Now, "asset_gen_lifecycle_test", false, false, false),
        };

    private static byte[] SerializeClumpBytes(params AtomicFlags[] flags)
    {
        var atomics = flags
            .Select(f => new Atomic_0014
            {
                atomicStruct = new AtomicStruct_0001(0, 0, f),
                atomicExtension = new Extension_0003(Array.Empty<RWSection>())
            })
            .ToArray();

        var clump = new Clump_0010(
            new FrameList_000E(Array.Empty<Frame>(), Array.Empty<Extension_0003>()),
            new GeometryList_001A(Array.Empty<Geometry_000F>()),
            atomics,
            new Extension_0003(Array.Empty<RWSection>()));

        return RenderWareModelSectionUtility.ExportSections([clump], new RWVersion(3, 5, 0, 0), treatStuffAsByteArray: false);
    }

    private static T GetPrivateField<T>(object target, string fieldName)
    {
        var field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        return (T)field.GetValue(target);
    }

    private static void SetPrivateField(object target, string fieldName, object value)
    {
        var field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        field.SetValue(target, value);
    }

    private static void InvokePrivateMethod(object target, string methodName, params object[] args)
    {
        var method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(method);
        method.Invoke(target, args);
    }

    private static void RunOnSta(Action action, TimeSpan? timeout = null)
    {
        Exception failure = null;
        var thread = new Thread(() =>
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException, threadScope: true);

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
