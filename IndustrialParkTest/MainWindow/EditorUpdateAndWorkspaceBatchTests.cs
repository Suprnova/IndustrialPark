using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Threading;
using Xunit;
using IndustrialPark.ArchiveEditors.Other;
using IndustrialPark.MainWindow.Other;

namespace IndustrialParkTest.MainWindow;

public class EditorUpdateAndWorkspaceBatchTests
{
    private sealed class CountingDisposable(Action onDispose) : IDisposable
    {
        private int disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) == 0)
                onDispose();
        }
    }

    [Fact]
    public void EditorUpdateClassifier_ClassifiesTexturesAndSoundsAsWorkspaceUiOnly()
    {
        var rwtx = new AssetWithData("TEX_TEST", AssetType.Texture, []);
        var rwtxHost = AssetHost.FromLegacy(rwtx, Platform.GameCube, rwtx.alignment);

        var sound = new AssetSound("SND_TEST", AssetType.Sound, GameVersion.BFBB, Platform.GameCube, []);
        var soundHost = AssetHost.FromLegacy(sound, Platform.GameCube, sound.alignment);

        var streamSound = new AssetSound("SNDS_TEST", AssetType.StreamingSound, GameVersion.BFBB, Platform.GameCube, []);
        var streamSoundHost = AssetHost.FromLegacy(streamSound, Platform.GameCube, streamSound.alignment);

        var timer = new TimerAsset { Id = new AssetId(0x100u), Name = "TIMR_EVIL" };
        var timerHost = AssetHost.FromEvilHop(timer, GameVersion.BFBB, Platform.GameCube);

        Assert.False(EditorUpdateClassifier.RequiresSceneMatrices(rwtxHost));
        Assert.False(EditorUpdateClassifier.RequiresSceneMatrices(soundHost));
        Assert.False(EditorUpdateClassifier.RequiresSceneMatrices(streamSoundHost));
        Assert.False(EditorUpdateClassifier.RequiresSceneMatrices(timerHost));

        Assert.Equal(EditorUpdateKind.WorkspaceUi, EditorUpdateClassifier.ClassifyHosts([rwtxHost]));
        Assert.Equal(EditorUpdateKind.WorkspaceUi, EditorUpdateClassifier.ClassifyHosts([soundHost, streamSoundHost]));
        Assert.Equal(EditorUpdateKind.WorkspaceUi, EditorUpdateClassifier.ClassifyHosts([rwtxHost, soundHost, timerHost]));
        Assert.Equal(EditorUpdateKind.None, EditorUpdateClassifier.ClassifyHosts(Array.Empty<AssetHost>()));
        Assert.Equal(EditorUpdateKind.None, EditorUpdateClassifier.ClassifyHosts(null));
    }

    [Fact]
    public void EditorUpdateClassifier_ClassifiesModelsAndEvilHopSpatialHostsWithSceneMatrices()
    {
        var modl = new AssetMODL("MODL_TEST", []);
        var modlHost = AssetHost.FromLegacy(modl, Platform.GameCube, modl.alignment);

        var evilSimple = new SimpleObjectAsset { Id = new AssetId(0x200u), Name = "SIMP_EVIL" };
        var evilSimpleHost = AssetHost.FromEvilHop(evilSimple, GameVersion.BFBB, Platform.GameCube);
        Assert.True(evilSimpleHost.IsEvilHopBacked);
        Assert.Null(evilSimpleHost.LegacyAsset);

        var evilMarker = new MarkerAsset { Id = new AssetId(0x201u), Name = "MRKR_EVIL" };
        var evilMarkerHost = AssetHost.FromEvilHop(evilMarker, GameVersion.BFBB, Platform.GameCube);
        Assert.True(evilMarkerHost.IsEvilHopBacked);

        var evilTrigger = new TriggerAsset { Id = new AssetId(0x202u), Name = "TRIG_EVIL" };
        var evilTriggerHost = AssetHost.FromEvilHop(evilTrigger, GameVersion.BFBB, Platform.GameCube);
        Assert.True(evilTriggerHost.IsEvilHopBacked);

        Assert.True(EditorUpdateClassifier.RequiresSceneMatrices(modlHost));
        Assert.True(EditorUpdateClassifier.RequiresSceneMatrices(evilSimpleHost));
        Assert.True(EditorUpdateClassifier.RequiresSceneMatrices(evilMarkerHost));
        Assert.True(EditorUpdateClassifier.RequiresSceneMatrices(evilTriggerHost));

        Assert.Equal(
            EditorUpdateKind.WorkspaceUi | EditorUpdateKind.SceneMatrices,
            EditorUpdateClassifier.ClassifyHosts([modlHost]));
        Assert.Equal(
            EditorUpdateKind.WorkspaceUi | EditorUpdateKind.SceneMatrices,
            EditorUpdateClassifier.ClassifyHosts([evilSimpleHost]));
        Assert.Equal(
            EditorUpdateKind.WorkspaceUi | EditorUpdateKind.SceneMatrices,
            EditorUpdateClassifier.ClassifyHosts([evilTriggerHost]));

        // Mixed batch with non-spatial + EvilHop spatial host still requests SceneMatrices
        var rwtx = new AssetWithData("TEX_MIX", AssetType.Texture, []);
        var rwtxHost = AssetHost.FromLegacy(rwtx, Platform.GameCube, rwtx.alignment);
        Assert.Equal(
            EditorUpdateKind.WorkspaceUi | EditorUpdateKind.SceneMatrices,
            EditorUpdateClassifier.ClassifyHosts([rwtxHost, evilSimpleHost]));
    }

    [Fact]
    public void WorkspaceBatchCoordinator_DefersBulkCloseUpdatesUntilOutermostScopeExits()
    {
        int pauseCount = 0;
        int pauseBegins = 0;
        int pauseEnds = 0;
        int closeAllCalls = 0;
        int visibilityCalls = 0;
        int toolbarCalls = 0;
        int statusCalls = 0;
        int gizmoCalls = 0;
        int matrixCalls = 0;
        var events = new List<string>();

        var coordinator = new WorkspaceBatchCoordinator(
            beginPauseMatrixRecalculation: () =>
            {
                pauseCount++;
                pauseBegins++;
                events.Add("pause:begin");
                return new CountingDisposable(() =>
                {
                    pauseCount--;
                    pauseEnds++;
                    events.Add("pause:end");
                });
            },
            isDisposed: () => false,
            isRendererDisposed: () => false,
            updateCloseAllState: () => { closeAllCalls++; events.Add("closeAll"); },
            setupAssetVisibilityButtons: () => { visibilityCalls++; events.Add("visibility"); },
            updateToolbarArchives: () => { toolbarCalls++; events.Add("toolbar"); },
            updateSelectedAssetStatusBarItem: () => { statusCalls++; events.Add("status"); },
            refreshGizmoSelectedAssets: () => { gizmoCalls++; events.Add("gizmo"); },
            recalculateAllMatrices: () =>
            {
                Assert.Equal(0, pauseCount);
                matrixCalls++;
                events.Add("matrices");
            });

        using (var outer = coordinator.BeginBatch())
        {
            Assert.True(coordinator.IsBatching);
            Assert.Equal(1, coordinator.Depth);
            Assert.Equal(1, pauseCount);

            using (var inner = coordinator.BeginBatch())
            {
                Assert.Equal(2, coordinator.Depth);
                Assert.Equal(1, pauseBegins);

                // Simulate closing 4 archives inside nested scopes
                for (int i = 0; i < 4; i++)
                {
                    coordinator.MarkDirty(
                        WorkspaceBatchDirtyFlags.SelectedStatus |
                        WorkspaceBatchDirtyFlags.GizmoSelection |
                        WorkspaceBatchDirtyFlags.Toolbar |
                        WorkspaceBatchDirtyFlags.CloseAllState |
                        WorkspaceBatchDirtyFlags.VisibilityButtons |
                        WorkspaceBatchDirtyFlags.SceneMatrices);
                }

                Assert.Equal(0, toolbarCalls);
                Assert.Equal(0, visibilityCalls);
                Assert.Equal(0, matrixCalls);

                // Double-disposing inner scope must not prematurely exit outer scope
                inner.Dispose();
                inner.Dispose();
            }

            Assert.True(coordinator.IsBatching);
            Assert.Equal(1, coordinator.Depth);
            Assert.Equal(1, pauseCount);
            Assert.Equal(0, toolbarCalls);
            Assert.Equal(0, visibilityCalls);
            Assert.Equal(0, matrixCalls);
        }

        Assert.False(coordinator.IsBatching);
        Assert.Equal(0, coordinator.Depth);
        Assert.Equal(0, pauseCount);
        Assert.Equal(1, pauseBegins);
        Assert.Equal(1, pauseEnds);
        Assert.Equal(1, closeAllCalls);
        Assert.Equal(1, visibilityCalls);
        Assert.Equal(1, toolbarCalls);
        Assert.Equal(1, statusCalls);
        Assert.Equal(1, gizmoCalls);
        Assert.Equal(1, matrixCalls);

        // Pause must end before matrices recalculate
        Assert.True(events.IndexOf("pause:end") < events.IndexOf("matrices"));
    }

    [Fact]
    public void WorkspaceBatchCoordinator_RestoresPauseCountAndFlushesOrSkipsSafelyOnExceptionCancellationAndDisposal()
    {
        int pauseCount = 0;
        bool formDisposed = false;
        bool rendererDisposed = false;
        int toolbarCalls = 0;
        int visibilityCalls = 0;
        int matrixCalls = 0;

        var coordinator = new WorkspaceBatchCoordinator(
            beginPauseMatrixRecalculation: () =>
            {
                pauseCount++;
                return new CountingDisposable(() => pauseCount--);
            },
            isDisposed: () => formDisposed,
            isRendererDisposed: () => rendererDisposed,
            setupAssetVisibilityButtons: () => visibilityCalls++,
            updateToolbarArchives: () => toolbarCalls++,
            recalculateAllMatrices: () => matrixCalls++);

        // Exception path when form is still alive: pause restored and dirty updates flush once
        Assert.Throws<InvalidOperationException>((Action)(() =>
        {
            using (coordinator.BeginBatch())
            {
                coordinator.MarkDirty(WorkspaceBatchDirtyFlags.Toolbar | WorkspaceBatchDirtyFlags.VisibilityButtons | WorkspaceBatchDirtyFlags.SceneMatrices);
                throw new InvalidOperationException("close failure");
            }
        }));

        Assert.Equal(0, pauseCount);
        Assert.Equal(1, toolbarCalls);
        Assert.Equal(1, visibilityCalls);
        Assert.Equal(1, matrixCalls);

        // Cancellation path when form becomes disposed: pause restored, all UI & matrix flushes skipped
        Assert.Throws<OperationCanceledException>((Action)(() =>
        {
            using (coordinator.BeginBatch())
            {
                coordinator.MarkDirty(WorkspaceBatchDirtyFlags.Toolbar | WorkspaceBatchDirtyFlags.VisibilityButtons | WorkspaceBatchDirtyFlags.SceneMatrices);
                formDisposed = true;
                throw new OperationCanceledException();
            }
        }));

        Assert.Equal(0, pauseCount);
        Assert.Equal(1, toolbarCalls);
        Assert.Equal(1, visibilityCalls);
        Assert.Equal(1, matrixCalls);

        // Renderer disposed while form alive: pause restored, UI flushes, matrix recalculation skipped
        formDisposed = false;
        using (coordinator.BeginBatch())
        {
            coordinator.MarkDirty(WorkspaceBatchDirtyFlags.Toolbar | WorkspaceBatchDirtyFlags.SceneMatrices);
            rendererDisposed = true;
        }

        Assert.Equal(0, pauseCount);
        Assert.Equal(2, toolbarCalls);
        Assert.Equal(1, matrixCalls);
    }

    [Fact]
    public void WorkspaceBatchCoordinator_FlushMatricesOnExitFalse_DefersUiAndSkipsMatrixFlush()
    {
        int pauseCount = 0;
        int toolbarCalls = 0;
        int matrixCalls = 0;

        var coordinator = new WorkspaceBatchCoordinator(
            beginPauseMatrixRecalculation: () =>
            {
                pauseCount++;
                return new CountingDisposable(() => pauseCount--);
            },
            isDisposed: () => false,
            isRendererDisposed: () => false,
            updateToolbarArchives: () => toolbarCalls++,
            recalculateAllMatrices: () => matrixCalls++);

        using (coordinator.BeginBatch(flushMatricesOnExit: false))
        {
            coordinator.MarkDirty(WorkspaceBatchDirtyFlags.Toolbar | WorkspaceBatchDirtyFlags.SceneMatrices);
        }

        Assert.Equal(0, pauseCount);
        Assert.Equal(1, toolbarCalls);
        Assert.Equal(0, matrixCalls);
    }

    [Fact]
    public void WorkspaceBatchCoordinator_MarkEditorUpdate_UiOnlySkipsSceneMatrices()
    {
        int closeAllCalls = 0;
        int visibilityCalls = 0;
        int toolbarCalls = 0;
        int matrixCalls = 0;

        var coordinator = new WorkspaceBatchCoordinator(
            beginPauseMatrixRecalculation: () => null,
            isDisposed: () => false,
            isRendererDisposed: () => false,
            updateCloseAllState: () => closeAllCalls++,
            setupAssetVisibilityButtons: () => visibilityCalls++,
            updateToolbarArchives: () => toolbarCalls++,
            recalculateAllMatrices: () => matrixCalls++);

        coordinator.MarkEditorUpdate(EditorUpdateKind.WorkspaceUi);

        Assert.Equal(1, closeAllCalls);
        Assert.Equal(1, visibilityCalls);
        Assert.Equal(0, toolbarCalls);
        Assert.Equal(0, matrixCalls);
    }
}
