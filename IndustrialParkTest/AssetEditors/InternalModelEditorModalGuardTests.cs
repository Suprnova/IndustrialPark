using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using IndustrialPark.Undo;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xunit;
using IndustrialPark.AssetEditors;

namespace IndustrialParkTest.AssetEditors;

[Collection("Asset reference display")]
public sealed class InternalModelEditorModalGuardTests
{
    [Theory]
    [InlineData(false, false, false, false, true, true, true, true)]
    [InlineData(false, false, false, false, true, false, false, true)]
    [InlineData(false, false, false, false, true, false, true, false)]
    [InlineData(false, false, false, false, false, true, true, false)]
    [InlineData(false, false, false, false, false, true, false, false)]
    [InlineData(false, false, false, false, false, false, false, false)]
    [InlineData(true, false, false, false, true, true, true, false)]
    [InlineData(false, true, false, false, true, true, true, false)]
    [InlineData(false, false, true, false, true, true, true, false)]
    [InlineData(false, false, true, false, true, false, false, false)]
    [InlineData(false, false, false, true, true, true, true, false)]
    [InlineData(false, false, false, true, true, false, false, false)]
    public void CanStartEditorAction_HardenedOverload_EnforcesLifecycleDisposingHostAndArchiveGuards(
        bool isClosed,
        bool isDisposed,
        bool isDisposing,
        bool isBusy,
        bool hasHost,
        bool hasArchive,
        bool requireArchive,
        bool expected)
    {
        AssetHost host = hasHost
            ? AssetHost.FromLegacy(new AssetMODL("start_guard_modl", CreateClumpBytes(AtomicFlags.Render)), Platform.GameCube)
            : null;
        Archive archive = hasArchive
            ? new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.UtcNow, "start_guard_archive", false, false, false)
            : null;

        Assert.Equal(
            expected,
            ModelEditorWorkflowCoordinator.CanStartEditorAction(
                isClosed,
                isDisposed,
                isDisposing,
                isBusy,
                host,
                archive,
                requireArchive));
    }

    [Theory]
    [InlineData(false, false, false, true, true, true)]
    [InlineData(true, false, false, true, true, false)]
    [InlineData(false, true, false, true, true, false)]
    [InlineData(false, false, true, true, true, false)]
    [InlineData(false, false, false, false, true, false)]
    [InlineData(false, false, false, true, false, false)]
    [InlineData(true, true, true, false, false, false)]
    public void ShouldReloadTableGridAfterRejectedEdit_ReloadsOnlyWhenOpenUndisposedWithHostAndArchive(
        bool isClosed,
        bool isDisposed,
        bool isDisposing,
        bool hasHost,
        bool hasArchive,
        bool expected)
    {
        AssetHost host = hasHost
            ? AssetHost.FromLegacy(new AssetMODL("table_reload_modl", CreateClumpBytes(AtomicFlags.Render)), Platform.GameCube)
            : null;
        Archive archive = hasArchive
            ? new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.UtcNow, "table_reload_archive", false, false, false)
            : null;

        Assert.Equal(
            expected,
            ModelEditorWorkflowCoordinator.ShouldReloadTableGridAfterRejectedEdit(
                isClosed,
                isDisposed,
                isDisposing,
                host,
                archive));
    }

    [Fact]
    public void TableAndAtomicsActionGuards_EnforceArchiveRequirementBusyStateAndStandaloneBehavior()
    {
        AssetHost host = AssetHost.FromLegacy(new AssetMODL("table_atomics_guard_modl", CreateClumpBytes(AtomicFlags.Render)), Platform.GameCube);
        var archive = new Archive(Platform.GameCube, GameVersion.BFBB, DateTime.UtcNow, "table_atomics_guard_archive", false, false, false);

        // Archive-backed idle editor allows both table actions (requireArchive: true) and buttonEditAtomics (requireArchive: false).
        Assert.True(ModelEditorWorkflowCoordinator.CanStartEditorAction(false, false, false, false, host, archive, requireArchive: true));
        Assert.True(ModelEditorWorkflowCoordinator.CanStartEditorAction(false, false, false, false, host, archive, requireArchive: false));

        // Standalone editor (no ArchiveEditor) blocks table actions but still allows buttonEditAtomics when idle.
        Assert.False(ModelEditorWorkflowCoordinator.CanStartEditorAction(false, false, false, false, host, currentArchive: null, requireArchive: true));
        Assert.True(ModelEditorWorkflowCoordinator.CanStartEditorAction(false, false, false, false, host, currentArchive: null, requireArchive: false));
        Assert.False(ModelEditorWorkflowCoordinator.ShouldReloadTableGridAfterRejectedEdit(false, false, false, host, currentArchive: null));

        // Busy archive-backed editor blocks both table actions and buttonEditAtomics, and requests table grid reload on rejected PropertyValueChanged.
        Assert.False(ModelEditorWorkflowCoordinator.CanStartEditorAction(false, false, false, isBusy: true, host, archive, requireArchive: true));
        Assert.False(ModelEditorWorkflowCoordinator.CanStartEditorAction(false, false, false, isBusy: true, host, archive, requireArchive: false));
        Assert.True(ModelEditorWorkflowCoordinator.ShouldReloadTableGridAfterRejectedEdit(false, false, false, host, archive));

        // Closed, disposed, or disposing editor blocks both and skips table grid reload.
        Assert.False(ModelEditorWorkflowCoordinator.CanStartEditorAction(isClosed: true, false, false, false, host, archive, requireArchive: true));
        Assert.False(ModelEditorWorkflowCoordinator.CanStartEditorAction(isClosed: true, false, false, false, host, archive, requireArchive: false));
        Assert.False(ModelEditorWorkflowCoordinator.ShouldReloadTableGridAfterRejectedEdit(isClosed: true, false, false, host, archive));

        Assert.False(ModelEditorWorkflowCoordinator.CanStartEditorAction(false, isDisposed: true, false, false, host, archive, requireArchive: true));
        Assert.False(ModelEditorWorkflowCoordinator.CanStartEditorAction(false, isDisposed: true, false, false, host, archive, requireArchive: false));
        Assert.False(ModelEditorWorkflowCoordinator.ShouldReloadTableGridAfterRejectedEdit(false, isDisposed: true, false, host, archive));

        Assert.False(ModelEditorWorkflowCoordinator.CanStartEditorAction(false, false, isDisposing: true, false, host, archive, requireArchive: true));
        Assert.False(ModelEditorWorkflowCoordinator.CanStartEditorAction(false, false, isDisposing: true, false, host, archive, requireArchive: false));
        Assert.False(ModelEditorWorkflowCoordinator.ShouldReloadTableGridAfterRejectedEdit(false, false, isDisposing: true, host, archive));
    }

    [Fact]
    public void EditorModalContext_CanContinueModalAction_RejectsReplacedHostArchiveGenerationAndLifecycle()
    {
        AssetHost originalHost = AssetHost.FromLegacy(
            new AssetMODL("modal_ctx_host_1", CreateClumpBytes(AtomicFlags.Render)),
            Platform.GameCube);
        AssetHost replacementHost = AssetHost.FromLegacy(
            new AssetMODL("modal_ctx_host_2", CreateClumpBytes(AtomicFlags.Render)),
            Platform.GameCube);
        var originalArchive = new Archive(
            Platform.GameCube,
            GameVersion.BFBB,
            DateTime.UtcNow,
            "modal_ctx_archive_1",
            false,
            false,
            false);
        var replacementArchive = new Archive(
            Platform.GameCube,
            GameVersion.BFBB,
            DateTime.UtcNow,
            "modal_ctx_archive_2",
            false,
            false,
            false);

        var context = new EditorModalContext(Generation: 3, ExpectedHost: originalHost, ExpectedArchive: originalArchive);

        Assert.True(InternalEditorActionHelper.CanContinueModalAction(
            context,
            isClosed: false,
            isDisposed: false,
            isBusy: false,
            currentGeneration: 3,
            currentHost: originalHost,
            currentArchive: originalArchive,
            requireArchive: true));

        // Replaced host is rejected even if generation and archive still match.
        Assert.False(InternalEditorActionHelper.CanContinueModalAction(
            context,
            isClosed: false,
            isDisposed: false,
            isBusy: false,
            currentGeneration: 3,
            currentHost: replacementHost,
            currentArchive: originalArchive,
            requireArchive: true));

        // Null current host is rejected.
        Assert.False(InternalEditorActionHelper.CanContinueModalAction(
            context,
            isClosed: false,
            isDisposed: false,
            isBusy: false,
            currentGeneration: 3,
            currentHost: null,
            currentArchive: originalArchive,
            requireArchive: false));

        // Replaced or cleared archive is rejected when archive continuity is required.
        Assert.False(InternalEditorActionHelper.CanContinueModalAction(
            context,
            isClosed: false,
            isDisposed: false,
            isBusy: false,
            currentGeneration: 3,
            currentHost: originalHost,
            currentArchive: replacementArchive,
            requireArchive: true));
        Assert.False(InternalEditorActionHelper.CanContinueModalAction(
            context,
            isClosed: false,
            isDisposed: false,
            isBusy: false,
            currentGeneration: 3,
            currentHost: originalHost,
            currentArchive: null,
            requireArchive: true));

        // Stale generation, closed, disposed/disposing, or busy states are rejected.
        Assert.False(InternalEditorActionHelper.CanContinueModalAction(
            context,
            isClosed: false,
            isDisposed: false,
            isBusy: false,
            currentGeneration: 4,
            currentHost: originalHost,
            currentArchive: originalArchive,
            requireArchive: true));
        Assert.False(InternalEditorActionHelper.CanContinueModalAction(
            context,
            isClosed: true,
            isDisposed: false,
            isBusy: false,
            currentGeneration: 3,
            currentHost: originalHost,
            currentArchive: originalArchive,
            requireArchive: true));
        Assert.False(InternalEditorActionHelper.CanContinueModalAction(
            context,
            isClosed: false,
            isDisposed: true,
            isBusy: false,
            currentGeneration: 3,
            currentHost: originalHost,
            currentArchive: originalArchive,
            requireArchive: true));
        Assert.False(InternalEditorActionHelper.CanContinueModalAction(
            context,
            isClosed: false,
            isDisposed: false,
            isBusy: true,
            currentGeneration: 3,
            currentHost: originalHost,
            currentArchive: originalArchive,
            requireArchive: true));
    }

    [Fact]
    public void CanContinueModalAction_RejectsArchiveReplacementAndPreservesStandaloneEditors()
    {
        RunOnSta(() =>
        {
            byte[] modelBytes = CreateClumpBytes(AtomicFlags.Render);
            var model = new AssetMODL("modal_archive_guard_model", (byte[])modelBytes.Clone());
            using var archiveEditor = CreateArchiveEditor(Platform.GameCube, GameVersion.BFBB);
            Archive originalArchive = archiveEditor.archive;
            originalArchive.AddNewAsset(model, originalArchive.GetOrCreateLayerOfType(LayerType.Model));

            var replacementArchive = new Archive(
                Platform.GameCube,
                GameVersion.BFBB,
                DateTime.UtcNow,
                "replacement_archive",
                false,
                false,
                false);

            using (var editor = new InternalModelEditor(model, archiveEditor))
            {
                EditorModalContext captured = editor.CaptureModalContext();
                Assert.Same(originalArchive, captured.ExpectedArchive);
                Assert.True(editor.CanContinueModalAction(captured, requireArchive: captured.ExpectedArchive != null));
                Assert.True(editor.CanContinueModalAction(captured, requireArchive: true));

                // Archive replaced while modal dialog is open (host & generation unchanged).
                archiveEditor.archive = replacementArchive;
                Assert.True(editor.IsAssetCurrent(captured.Generation, captured.ExpectedHost));
                Assert.False(editor.IsForArchive(captured.ExpectedArchive));
                Assert.False(editor.CanContinueModalAction(captured, requireArchive: captured.ExpectedArchive != null));
                Assert.False(editor.CanContinueModalAction(captured, requireArchive: true));

                // Archive cleared while modal dialog is open.
                archiveEditor.archive = null;
                Assert.False(editor.CanContinueModalAction(captured, requireArchive: captured.ExpectedArchive != null));
                Assert.False(editor.CanContinueModalAction(captured, requireArchive: true));

                // Restoring original archive makes context valid again.
                archiveEditor.archive = originalArchive;
                Assert.True(editor.CanContinueModalAction(captured, requireArchive: captured.ExpectedArchive != null));
            }

            // Standalone editor (no ArchiveEditor) allows non-archive-required flows and rejects archive-required flows.
            var standaloneModel = new AssetMODL("standalone_guard_model", (byte[])modelBytes.Clone());
            using (var standaloneEditor = new InternalModelEditor(standaloneModel, archive: null))
            {
                EditorModalContext standaloneContext = standaloneEditor.CaptureModalContext();
                Assert.Null(standaloneContext.ExpectedArchive);
                Assert.True(standaloneEditor.CanContinueModalAction(standaloneContext, requireArchive: standaloneContext.ExpectedArchive != null));
                Assert.False(standaloneEditor.CanContinueModalAction(standaloneContext, requireArchive: true));
            }
        });
    }

    [Fact]
    public void ImportModelPredicate_WithCapturedModalContext_BlocksApplyAfterArchiveReplacement()
    {
        RunOnSta(() =>
        {
            byte[] initialBytes = CreateClumpBytes(AtomicFlags.Render);
            byte[] importedBytes = CreateClumpBytes(AtomicFlags.CollisionTestAndRender);
            var model = new AssetMODL("import_archive_guard_model", (byte[])initialBytes.Clone());

            using var archiveEditor = CreateArchiveEditor(Platform.GameCube, GameVersion.BFBB);
            Archive originalArchive = archiveEditor.archive;
            originalArchive.AddNewAsset(model, originalArchive.GetOrCreateLayerOfType(LayerType.Model));

            var replacementArchive = new Archive(
                Platform.GameCube,
                GameVersion.BFBB,
                DateTime.UtcNow,
                "replacement_import_archive",
                false,
                false,
                false);

            using var editor = new InternalModelEditor(model, archiveEditor);
            EditorModalContext context = editor.CaptureModalContext();
            bool busy = false;
            bool uiAllowedAfterSwap = true;
            bool applied = false;

            Task<bool> importTask = ModelExportAndCollisionCoordinator.RunGuardedModelImportAsync(
                isBusy: () => busy,
                setBusy: state => busy = state,
                acquireModelAsync: () =>
                {
                    archiveEditor.archive = replacementArchive;
                    uiAllowedAfterSwap = editor.IsAssetCurrent(context.Generation, context.ExpectedHost)
                        && editor.IsForArchive(context.ExpectedArchive);
                    return Task.FromResult((byte[])importedBytes.Clone());
                },
                applyModel: newData =>
                {
                    applied = true;
                    model.Data = newData;
                },
                isDisposed: () => false,
                canApply: () => editor.IsAssetCurrent(context.Generation, context.ExpectedHost)
                    && editor.IsForArchive(context.ExpectedArchive));

            bool result = WaitWithDoEvents(importTask, TimeSpan.FromSeconds(5));
            Assert.False(result);
            Assert.False(uiAllowedAfterSwap);
            Assert.False(applied);
            Assert.Equal(initialBytes, model.Data);
        });
    }

    [Fact]
    public void AsyncRunners_RejectPreStaleModalContextWithoutExecutingWork()
    {
        RunOnSta(() =>
        {
            byte[] initialBytes = CreateClumpBytes(AtomicFlags.Render);
            byte[] mutatedBytes = CreateClumpBytes(AtomicFlags.CollisionTestAndRender);
            var model = new AssetMODL("prestale_async_model", (byte[])initialBytes.Clone());

            using var archiveEditor = CreateArchiveEditor(Platform.GameCube, GameVersion.BFBB);
            Archive originalArchive = archiveEditor.archive;
            originalArchive.AddNewAsset(model, originalArchive.GetOrCreateLayerOfType(LayerType.Model));

            var replacementArchive = new Archive(
                Platform.GameCube,
                GameVersion.BFBB,
                DateTime.UtcNow,
                "replacement_prestale_archive",
                false,
                false,
                false);

            using var editor = new InternalModelEditor(model, archiveEditor);
            EditorModalContext staleContext = editor.CaptureModalContext();

            // Swap archive before invoking any async runner.
            archiveEditor.archive = replacementArchive;

            bool transformWorkRan = false;
            bool transformAfterApply = false;
            Exception transformError = null;
            var transformResult = WaitWithDoEvents(
                editor.RunModelTransformAsync(
                    "Stale Transform",
                    "Transforming...",
                    (_, _) =>
                    {
                        transformWorkRan = true;
                        return Task.FromResult((mutatedBytes, new RWVersion(3, 5, 0, 0)));
                    },
                    onAfterApply: _ => transformAfterApply = true,
                    onError: ex => transformError = ex,
                    modalContext: staleContext),
                TimeSpan.FromSeconds(5));

            Assert.False(transformResult.Executed);
            Assert.False(transformWorkRan);
            Assert.False(transformAfterApply);
            Assert.Null(transformError);
            Assert.Equal(initialBytes, model.Data);

            bool exportWorkRan = false;
            IReadOnlyList<string> exportWarnings = null;
            Exception exportError = null;
            var exportResult = WaitWithDoEvents(
                editor.RunExportModelAsync(
                    model.assetName,
                    (_, _) =>
                    {
                        exportWorkRan = true;
                        return Task.FromResult<IReadOnlyList<string>>(["stale warning"]);
                    },
                    warnings => exportWarnings = warnings,
                    ex => exportError = ex,
                    modalContext: staleContext),
                TimeSpan.FromSeconds(5));

            Assert.False(exportResult.Executed);
            Assert.False(exportWorkRan);
            Assert.Null(exportWarnings);
            Assert.Null(exportError);

            bool buildWorkRan = false;
            Exception buildError = null;
            var buildResult = WaitWithDoEvents(
                editor.RunBuildCollisionTreeAsync(
                    model.assetName,
                    (_, _) =>
                    {
                        buildWorkRan = true;
                        return Task.FromResult((mutatedBytes, new RWVersion(3, 5, 0, 0)));
                    },
                    ex => buildError = ex,
                    modalContext: staleContext),
                TimeSpan.FromSeconds(5));

            Assert.False(buildResult.Executed);
            Assert.False(buildWorkRan);
            Assert.Null(buildError);
            Assert.Equal(initialBytes, model.Data);

            bool importCollWorkRan = false;
            Exception importCollError = null;
            var importCollResult = WaitWithDoEvents(
                editor.RunImportCollisionModelAsync(
                    originalArchive,
                    "stale_coll.obj",
                    (_, _) =>
                    {
                        importCollWorkRan = true;
                        return Task.FromResult(mutatedBytes);
                    },
                    ex => importCollError = ex,
                    modalContext: staleContext),
                TimeSpan.FromSeconds(5));

            Assert.False(importCollResult.Executed);
            Assert.False(importCollWorkRan);
            Assert.Null(importCollError);
        });
    }

    [Fact]
    public void AsyncRunners_WithModalContext_SuppressCallbacksOnMidFlightArchiveSwap()
    {
        RunOnSta(() =>
        {
            var ct = TestContext.Current.CancellationToken;
            byte[] initialBytes = CreateClumpBytes(AtomicFlags.Render);
            byte[] mutatedBytes = CreateClumpBytes(AtomicFlags.CollisionTestAndRender);
            var model = new AssetMODL("midflight_archive_model", (byte[])initialBytes.Clone());

            using var archiveEditor = CreateArchiveEditor(Platform.GameCube, GameVersion.BFBB);
            Archive originalArchive = archiveEditor.archive;
            originalArchive.AddNewAsset(model, originalArchive.GetOrCreateLayerOfType(LayerType.Model));

            var replacementArchive = new Archive(
                Platform.GameCube,
                GameVersion.BFBB,
                DateTime.UtcNow,
                "replacement_midflight_archive",
                false,
                false,
                false);

            using var editor = new InternalModelEditor(model, archiveEditor);
            editor.Show();

            // 1. RunModelTransformAsync: mid-flight archive swap suppresses data mutation and onAfterApply.
            using (var started = new ManualResetEventSlim(false))
            using (var release = new ManualResetEventSlim(false))
            {
                EditorModalContext context = editor.CaptureModalContext();
                bool afterApplyCalled = false;
                Exception reportedError = null;

                var task = editor.RunModelTransformAsync(
                    "Mid-Flight Transform",
                    "Transforming...",
                    async (_, _) =>
                    {
                        started.Set();
                        await Task.Run(() => release.Wait(TimeSpan.FromSeconds(5), ct), ct).ConfigureAwait(false);
                        return (mutatedBytes, new RWVersion(3, 5, 0, 0));
                    },
                    onAfterApply: _ => afterApplyCalled = true,
                    onError: ex => reportedError = ex,
                    modalContext: context);

                Assert.True(started.Wait(TimeSpan.FromSeconds(5), ct));
                archiveEditor.archive = replacementArchive;
                release.Set();

                var result = WaitWithDoEvents(task, TimeSpan.FromSeconds(5));
                Assert.True(result.Succeeded);
                Assert.False(afterApplyCalled);
                Assert.Null(reportedError);
                Assert.Equal(initialBytes, model.Data);
            }

            archiveEditor.archive = originalArchive;

            // 2. RunExportModelAsync: mid-flight archive swap suppresses error callback.
            using (var started = new ManualResetEventSlim(false))
            using (var release = new ManualResetEventSlim(false))
            {
                EditorModalContext context = editor.CaptureModalContext();
                IReadOnlyList<string> reportedWarnings = null;
                Exception reportedError = null;

                var task = editor.RunExportModelAsync(
                    model.assetName,
                    async (_, _) =>
                    {
                        started.Set();
                        await Task.Run(() => release.Wait(TimeSpan.FromSeconds(5), ct), ct).ConfigureAwait(false);
                        throw new IOException("stale export failure");
                    },
                    warnings => reportedWarnings = warnings,
                    ex => reportedError = ex,
                    modalContext: context);

                Assert.True(started.Wait(TimeSpan.FromSeconds(5), ct));
                archiveEditor.archive = replacementArchive;
                release.Set();

                var result = WaitWithDoEvents(task, TimeSpan.FromSeconds(5));
                Assert.NotNull(result.Error);
                Assert.Null(reportedWarnings);
                Assert.Null(reportedError);
            }

            archiveEditor.archive = originalArchive;

            // 3. RunBuildCollisionTreeAsync: mid-flight archive swap suppresses data mutation.
            using (var started = new ManualResetEventSlim(false))
            using (var release = new ManualResetEventSlim(false))
            {
                EditorModalContext context = editor.CaptureModalContext();
                Exception reportedError = null;

                var task = editor.RunBuildCollisionTreeAsync(
                    model.assetName,
                    async (_, _) =>
                    {
                        started.Set();
                        await Task.Run(() => release.Wait(TimeSpan.FromSeconds(5), ct), ct).ConfigureAwait(false);
                        return (mutatedBytes, new RWVersion(3, 5, 0, 0));
                    },
                    ex => reportedError = ex,
                    modalContext: context);

                Assert.True(started.Wait(TimeSpan.FromSeconds(5), ct));
                archiveEditor.archive = replacementArchive;
                release.Set();

                var result = WaitWithDoEvents(task, TimeSpan.FromSeconds(5));
                Assert.True(result.Succeeded);
                Assert.Null(reportedError);
                Assert.Equal(initialBytes, model.Data);
            }
        });
    }

    private static ArchiveEditor CreateArchiveEditor(Platform platform, GameVersion game) =>
        new(null, null)
        {
            archive = new Archive(platform, game, DateTime.UtcNow, "model_modal_guard_test", false, false, false),
        };

    private static byte[] CreateClumpBytes(params AtomicFlags[] flags)
    {
        var atomics = new Atomic_0014[flags.Length];
        for (int i = 0; i < flags.Length; i++)
        {
            atomics[i] = new Atomic_0014
            {
                atomicStruct = new AtomicStruct_0001(0, 0, flags[i]),
                atomicExtension = new Extension_0003(Array.Empty<RWSection>()),
            };
        }

        var clump = new Clump_0010(
            new FrameList_000E(Array.Empty<Frame>(), Array.Empty<Extension_0003>()),
            new GeometryList_001A(Array.Empty<Geometry_000F>()),
            atomics,
            new Extension_0003(Array.Empty<RWSection>()));

        return RenderWareModelSectionUtility.ExportSections([clump], new RWVersion(3, 5, 0, 0), treatStuffAsByteArray: false);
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
