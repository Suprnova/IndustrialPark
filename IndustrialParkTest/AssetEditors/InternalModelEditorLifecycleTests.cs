using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Xunit;
using IndustrialPark.AssetEditors;
using IndustrialPark.Rendering;

namespace IndustrialParkTest.AssetEditors;

[Collection("Asset reference display")]
public class InternalModelEditorLifecycleTests
{
    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    public void CanContinueModalAction_CoversCurrentAndBusyCombinations(
        bool isAssetCurrent,
        bool isBusy,
        bool expected)
    {
        Assert.Equal(expected, ModelEditorWorkflowCoordinator.CanContinueModalAction(isAssetCurrent, isBusy));
    }

    [Fact]
    public void CanContinueModalAction_RejectsStaleGenerationHostReplacementClosedLifecycleAndBusyCoordinator()
    {
        var lifecycle = new EditorLifecycleHelper();
        bool busy = false;
        using var coordinator = lifecycle.Track(new AsyncProgressCoordinator(isExternalBusy: () => busy));

        long currentGeneration = 0;
        var host1 = AssetHost.FromLegacy(new AssetMODL("modal_guard_modl", CreateClumpBytes()), Platform.GameCube);
        var host2 = AssetHost.FromLegacy(new AssetMODL("modal_guard_modl", CreateClumpBytes()), Platform.GameCube);
        AssetHost currentHost = host1;

        bool IsCurrent(long capturedGen, AssetHost expectedHost) =>
            !lifecycle.IsClosed &&
            currentGeneration == capturedGen &&
            ReferenceEquals(currentHost, expectedHost);

        // Capture generation & host before modal dialog opens.
        long capturedGeneration = currentGeneration;
        AssetHost capturedHost = currentHost;
        Assert.True(ModelEditorWorkflowCoordinator.CanContinueModalAction(
            IsCurrent(capturedGeneration, capturedHost),
            coordinator.IsRunning));

        // 1. Busy coordinator rejects continuation even when generation and host match.
        busy = true;
        Assert.False(ModelEditorWorkflowCoordinator.CanContinueModalAction(
            IsCurrent(capturedGeneration, capturedHost),
            coordinator.IsRunning));
        busy = false;

        // 2. Asset replacement increments generation and swaps host -> stale modal dialog aborts.
        currentGeneration++;
        currentHost = host2;
        Assert.False(ModelEditorWorkflowCoordinator.CanContinueModalAction(
            IsCurrent(capturedGeneration, capturedHost),
            coordinator.IsRunning));

        // 3. New generation + new host is valid until lifecycle closes.
        long nextGeneration = currentGeneration;
        AssetHost nextHost = currentHost;
        Assert.True(ModelEditorWorkflowCoordinator.CanContinueModalAction(
            IsCurrent(nextGeneration, nextHost),
            coordinator.IsRunning));

        // 4. Confirmed close rejects continuation.
        Assert.True(lifecycle.CompleteClose(cancelled: false));
        Assert.False(ModelEditorWorkflowCoordinator.CanContinueModalAction(
            IsCurrent(nextGeneration, nextHost),
            coordinator.IsRunning));
    }

    [Fact]
    public void ClearAtomicHighlight_ResetsModelHighlightToNegativeOne_AndHandlesMissingModel()
    {
        var renderedModel = (RenderWareModelFile)RuntimeHelpers.GetUninitializedObject(typeof(RenderWareModelFile));
        renderedModel.highlightAtomic = 3;

        var models = new Dictionary<uint, RenderWareModelFile>
        {
            [0x12345678u] = renderedModel,
        };

        Assert.True(ModelEditorWorkflowCoordinator.ClearAtomicHighlight(
            0x12345678u,
            id => models.TryGetValue(id, out var found) ? found : null));
        Assert.Equal(-1, renderedModel.highlightAtomic);

        Assert.False(ModelEditorWorkflowCoordinator.ClearAtomicHighlight(
            0xDEADBEEFu,
            id => models.TryGetValue(id, out var found) ? found : null));
        Assert.False(ModelEditorWorkflowCoordinator.ClearAtomicHighlight(0x12345678u, resolveModel: null));
    }

    [Fact]
    public void HighlightAtomic_ClearsOnConfirmedCloseAndAssetReplacement_AndPreservesOnCancelledClose()
    {
        var modelA = (RenderWareModelFile)RuntimeHelpers.GetUninitializedObject(typeof(RenderWareModelFile));
        var modelB = (RenderWareModelFile)RuntimeHelpers.GetUninitializedObject(typeof(RenderWareModelFile));
        modelA.highlightAtomic = 2;
        modelB.highlightAtomic = 4;

        var models = new Dictionary<uint, RenderWareModelFile>
        {
            [0x1000u] = modelA,
            [0x2000u] = modelB,
        };
        RenderWareModelFile Resolve(uint id) => models.TryGetValue(id, out var m) ? m : null;

        uint highlightedAssetId = 0x1000u;
        var lifecycle = new EditorLifecycleHelper();
        lifecycle.OnConfirmedClose(() => ModelEditorWorkflowCoordinator.ClearAtomicHighlight(highlightedAssetId, Resolve));

        // Cancelled close must NOT clear highlightAtomic.
        Assert.False(lifecycle.CompleteClose(cancelled: true));
        Assert.Equal(2, modelA.highlightAtomic);

        // Asset replacement clears the previous asset's highlight before updating tracked asset ID.
        ModelEditorWorkflowCoordinator.ClearAtomicHighlight(highlightedAssetId, Resolve);
        highlightedAssetId = 0x2000u;
        Assert.Equal(-1, modelA.highlightAtomic);
        Assert.Equal(4, modelB.highlightAtomic);

        // Confirmed close (e.g. docked disposal calling Lifecycle.CompleteClose(cancelled: false)) clears active highlight.
        Assert.True(lifecycle.CompleteClose(cancelled: false));
        Assert.Equal(-1, modelB.highlightAtomic);
    }

    [Theory]
    [InlineData(false, false, false, true, false, true)]
    [InlineData(true, false, false, true, false, false)]
    [InlineData(false, true, false, true, false, false)]
    [InlineData(false, false, true, true, false, false)]
    [InlineData(false, false, false, false, false, false)]
    [InlineData(false, false, false, true, true, false)]
    [InlineData(true, true, true, false, true, false)]
    public void CanHandleHighlightChange_EnforcesLifecycleDisposingHostAndSuppressionGuards(
        bool isClosed,
        bool isDisposed,
        bool isDisposing,
        bool hasHost,
        bool isProgrammaticUpdate,
        bool expected)
    {
        AssetHost host = hasHost
            ? AssetHost.FromLegacy(new AssetMODL("highlight_guard_modl", CreateClumpBytes()), Platform.GameCube)
            : null;

        Assert.Equal(
            expected,
            ModelEditorWorkflowCoordinator.CanHandleHighlightChange(
                isClosed,
                isDisposed,
                isDisposing,
                host,
                isProgrammaticUpdate));
    }

    [Fact]
    public void TryApplyAtomicHighlight_UpdatesModelOnlyWhenAllowed()
    {
        var model = (RenderWareModelFile)RuntimeHelpers.GetUninitializedObject(typeof(RenderWareModelFile));
        model.highlightAtomic = -1;
        var host = AssetHost.FromLegacy(new AssetMODL("highlight_apply_modl", CreateClumpBytes()), Platform.GameCube);

        var models = new Dictionary<uint, RenderWareModelFile>
        {
            [0x1234u] = model,
        };
        RenderWareModelFile Resolve(uint id) => models.TryGetValue(id, out var found) ? found : null;

        // Allowed update writes highlightAtomic and returns updated asset ID.
        Assert.True(ModelEditorWorkflowCoordinator.TryApplyAtomicHighlight(
            isClosed: false,
            isDisposed: false,
            isDisposing: false,
            host,
            isProgrammaticUpdate: false,
            assetId: 0x1234u,
            highlightAtomic: 5,
            Resolve,
            out uint updatedId));
        Assert.Equal(0x1234u, updatedId);
        Assert.Equal(5, model.highlightAtomic);

        // Suppressed update is ignored and does not mutate highlightAtomic.
        Assert.False(ModelEditorWorkflowCoordinator.TryApplyAtomicHighlight(
            isClosed: false,
            isDisposed: false,
            isDisposing: false,
            host,
            isProgrammaticUpdate: true,
            assetId: 0x1234u,
            highlightAtomic: -1,
            Resolve,
            out uint suppressedId));
        Assert.Equal(0u, suppressedId);
        Assert.Equal(5, model.highlightAtomic);

        // Closed, disposed, disposing, or null host are rejected without mutating highlightAtomic.
        Assert.False(ModelEditorWorkflowCoordinator.TryApplyAtomicHighlight(true, false, false, host, false, 0x1234u, 2, Resolve, out _));
        Assert.False(ModelEditorWorkflowCoordinator.TryApplyAtomicHighlight(false, true, false, host, false, 0x1234u, 2, Resolve, out _));
        Assert.False(ModelEditorWorkflowCoordinator.TryApplyAtomicHighlight(false, false, true, host, false, 0x1234u, 2, Resolve, out _));
        Assert.False(ModelEditorWorkflowCoordinator.TryApplyAtomicHighlight(false, false, false, null, false, 0x1234u, 2, Resolve, out _));
        Assert.Equal(5, model.highlightAtomic);
    }

    [Fact]
    public void SyncAtomicHighlightOnAssetReplaced_ClearsPreviousModelResetsControlAndSuppressesReentrancy()
    {
        var modelA = (RenderWareModelFile)RuntimeHelpers.GetUninitializedObject(typeof(RenderWareModelFile));
        var modelB = (RenderWareModelFile)RuntimeHelpers.GetUninitializedObject(typeof(RenderWareModelFile));
        modelA.highlightAtomic = 3;
        modelB.highlightAtomic = 7;

        var models = new Dictionary<uint, RenderWareModelFile>
        {
            [0x1000u] = modelA,
            [0x2000u] = modelB,
        };
        RenderWareModelFile Resolve(uint id) => models.TryGetValue(id, out var m) ? m : null;

        var hostB = AssetHost.FromLegacy(new AssetMODL("highlight_swap_modl", CreateClumpBytes()), Platform.GameCube);
        bool suppressHighlightValueChanged = false;
        int numericControlValue = 3;
        int reentrantHandlerCalls = 0;
        int reentrantApplies = 0;

        uint highlightedAssetId = 0x1000u;
        highlightedAssetId = ModelEditorWorkflowCoordinator.SyncAtomicHighlightOnAssetReplaced(
            previousAssetId: highlightedAssetId,
            replacementAssetId: 0x2000u,
            Resolve,
            suppressed => suppressHighlightValueChanged = suppressed,
            resetHighlightControl: () =>
            {
                Assert.True(suppressHighlightValueChanged);
                numericControlValue = -1;
                // Simulate WinForms numericHighlightAtomic.ValueChanged firing synchronously during reset.
                reentrantHandlerCalls++;
                if (ModelEditorWorkflowCoordinator.TryApplyAtomicHighlight(
                        isClosed: false,
                        isDisposed: false,
                        isDisposing: false,
                        hostB,
                        suppressHighlightValueChanged,
                        assetId: 0x2000u,
                        highlightAtomic: numericControlValue,
                        Resolve,
                        out _))
                {
                    reentrantApplies++;
                }
            });

        Assert.Equal(0x2000u, highlightedAssetId);
        Assert.Equal(-1, modelA.highlightAtomic);
        Assert.Equal(7, modelB.highlightAtomic); // Replacement model was NOT overwritten by re-entrant ValueChanged.
        Assert.Equal(-1, numericControlValue);
        Assert.Equal(1, reentrantHandlerCalls);
        Assert.Equal(0, reentrantApplies);
        Assert.False(suppressHighlightValueChanged);
    }

    [Fact]
    public void ResetAtomicHighlight_ClearsModelSuppressesReentrancyAndRestoresFlagOnException()
    {
        var model = (RenderWareModelFile)RuntimeHelpers.GetUninitializedObject(typeof(RenderWareModelFile));
        model.highlightAtomic = 4;
        var host = AssetHost.FromLegacy(new AssetMODL("highlight_reset_modl", CreateClumpBytes()), Platform.GameCube);

        bool suppressHighlightValueChanged = false;
        int numericControlValue = 4;
        bool reentrantApplied = false;

        Assert.True(ModelEditorWorkflowCoordinator.ResetAtomicHighlight(
            0x3000u,
            id => id == 0x3000u ? model : null,
            suppressed => suppressHighlightValueChanged = suppressed,
            resetHighlightControl: () =>
            {
                Assert.True(suppressHighlightValueChanged);
                numericControlValue = -1;
                reentrantApplied = ModelEditorWorkflowCoordinator.TryApplyAtomicHighlight(
                    isClosed: false,
                    isDisposed: false,
                    isDisposing: false,
                    host,
                    suppressHighlightValueChanged,
                    assetId: 0x3000u,
                    highlightAtomic: numericControlValue,
                    id => id == 0x3000u ? model : null,
                    out _);
            }));

        Assert.Equal(-1, model.highlightAtomic);
        Assert.Equal(-1, numericControlValue);
        Assert.False(reentrantApplied);
        Assert.False(suppressHighlightValueChanged);

        // Even if the UI control reset throws, programmatic suppression must be restored to false.
        Assert.Throws<InvalidOperationException>(() =>
            ModelEditorWorkflowCoordinator.ResetAtomicHighlight(
                0x3000u,
                id => id == 0x3000u ? model : null,
                suppressed => suppressHighlightValueChanged = suppressed,
                resetHighlightControl: () => throw new InvalidOperationException("control error")));
        Assert.False(suppressHighlightValueChanged);
    }

    [Theory]
    [InlineData(false, false, true, true)]
    [InlineData(true, false, true, false)]
    [InlineData(false, true, true, false)]
    [InlineData(false, false, false, false)]
    [InlineData(true, true, true, false)]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(true, true, false, false)]
    public void CanRefreshPropertyGrid_RequiresOpenUndisposedCreatedHandle(
        bool isClosed,
        bool isDisposed,
        bool isHandleCreated,
        bool expected)
    {
        Assert.Equal(expected, ModelEditorWorkflowCoordinator.CanRefreshPropertyGrid(isClosed, isDisposed, isHandleCreated));
    }

    [Fact]
    public async Task PostImportExportButtonRefresh_EnablesExportWhenNonNativeModelReplacesPs2NativeModel()
    {
        byte[] nonNativeBytes = CreateClumpBytes();
        var model = new AssetMODL("ps2_native_model", (byte[])nonNativeBytes.Clone());
        model.SetNativeDataFlag(true);
        // Simulate renderer reload triggered by asset.InvokePropertyChanged(true) updating IsNativeData.
        model.PropertyChanged += _ => model.SetNativeDataFlag(false);

        bool exportButtonEnabled = ModelExportAndCollisionCoordinator.CanExportModel(model.IsNativeData, Platform.PlayStation2);
        Assert.False(exportButtonEnabled);

        bool busy = false;
        using var coordinator = new AsyncProgressCoordinator(isExternalBusy: () => busy);

        // 1. Stale import does NOT apply or flip exportButtonEnabled.
        bool staleApplied = await ModelExportAndCollisionCoordinator.RunGuardedModelImportAsync(
            isBusy: () => coordinator.IsRunning,
            setBusy: state => busy = state,
            acquireModelAsync: () => Task.FromResult((byte[])nonNativeBytes.Clone()),
            applyModel: newModel =>
            {
                model.Data = newModel;
                model.InvokePropertyChanged(true);
                exportButtonEnabled = ModelExportAndCollisionCoordinator.CanExportModel(model.IsNativeData, Platform.PlayStation2);
            },
            isDisposed: () => false,
            canApply: () => false);

        Assert.False(staleApplied);
        Assert.True(model.IsNativeData);
        Assert.False(exportButtonEnabled);

        // 2. Valid import updates model.Data, notifies listeners (clearing native flag), and immediately refreshes export button state.
        bool applied = await ModelExportAndCollisionCoordinator.RunGuardedModelImportAsync(
            isBusy: () => coordinator.IsRunning,
            setBusy: state => busy = state,
            acquireModelAsync: () => Task.FromResult((byte[])nonNativeBytes.Clone()),
            applyModel: newModel =>
            {
                model.Data = newModel;
                model.InvokePropertyChanged(true);
                exportButtonEnabled = ModelExportAndCollisionCoordinator.CanExportModel(model.IsNativeData, Platform.PlayStation2);
            },
            isDisposed: () => false,
            canApply: () => true);

        Assert.True(applied);
        Assert.False(model.IsNativeData);
        Assert.True(exportButtonEnabled);
    }

    [Theory]
    [InlineData(false, false, false, false, false, true)]  // busy-rejected / invalid-index / gated
    [InlineData(false, false, true, true, false, true)]    // canceled
    [InlineData(false, false, true, false, false, true)]   // stale-unapplied or failed without apply
    [InlineData(false, false, true, false, true, false)]   // applied
    [InlineData(true, false, false, false, false, false)]  // closed
    [InlineData(true, false, true, true, false, false)]    // closed + canceled
    [InlineData(true, false, true, false, false, false)]   // closed + unapplied
    [InlineData(false, true, false, false, false, false)]  // disposed
    [InlineData(false, true, true, true, false, false)]    // disposed + canceled
    [InlineData(false, true, true, false, false, false)]   // disposed + unapplied
    [InlineData(true, true, false, false, false, false)]   // closed + disposed
    public void ShouldRefreshAtomicFlagsUi_CoversLifecycleAndOutcomeCombinations(
        bool isClosed,
        bool isDisposed,
        bool executed,
        bool canceled,
        bool applied,
        bool expected)
    {
        Assert.Equal(
            expected,
            ModelEditorWorkflowCoordinator.ShouldRefreshAtomicFlagsUi(isClosed, isDisposed, executed, canceled, applied));
    }

    [Fact]
    public void AtomicFlagPreflightRejections_RequireRefreshOnlyWhenOpenAndUndisposed()
    {
        // Busy-rejected while open and undisposed -> must resync UI.
        Assert.False(ModelEditorWorkflowCoordinator.CanStartEditorAction(isClosed: false, isDisposed: false, isBusy: true));
        Assert.True(ModelEditorWorkflowCoordinator.ShouldRefreshAtomicFlagsUi(
            isClosed: false,
            isDisposed: false,
            executed: false,
            canceled: false,
            applied: false));

        // Invalid-index / null flags while open and undisposed -> must resync UI.
        Assert.False(ModelEditorWorkflowCoordinator.TryBuildUpdatedAtomicFlags(
            [AtomicFlags.Render],
            index: 1,
            AtomicFlags.CollisionTest,
            out _));
        Assert.False(ModelEditorWorkflowCoordinator.TryBuildUpdatedAtomicFlags(
            null,
            index: 0,
            AtomicFlags.CollisionTest,
            out _));
        Assert.True(ModelEditorWorkflowCoordinator.ShouldRefreshAtomicFlagsUi(
            isClosed: false,
            isDisposed: false,
            executed: false,
            canceled: false,
            applied: false));

        // Closed or disposed -> must skip UI updates.
        Assert.False(ModelEditorWorkflowCoordinator.CanStartEditorAction(isClosed: true, isDisposed: false, isBusy: false));
        Assert.False(ModelEditorWorkflowCoordinator.ShouldRefreshAtomicFlagsUi(
            isClosed: true,
            isDisposed: false,
            executed: false,
            canceled: false,
            applied: false));
        Assert.False(ModelEditorWorkflowCoordinator.CanStartEditorAction(isClosed: false, isDisposed: true, isBusy: false));
        Assert.False(ModelEditorWorkflowCoordinator.ShouldRefreshAtomicFlagsUi(
            isClosed: false,
            isDisposed: true,
            executed: false,
            canceled: false,
            applied: false));
    }

    [Fact]
    public async Task AtomicFlagTransformOutcomes_WithAsyncProgressCoordinator_DecideRefreshAccurately()
    {
        var lifecycle = new EditorLifecycleHelper();
        bool externalBusy = false;
        using var coordinator = lifecycle.Track(new AsyncProgressCoordinator(isExternalBusy: () => externalBusy));
        var ct = TestContext.Current.CancellationToken;

        // 1. Gated (Executed = false, Canceled = false) -> requires refresh while open.
        externalBusy = true;
        bool gatedApplied = false;
        var gatedResult = await coordinator.RunAsync(
            "Updating Atomic Flags",
            (_, _) => Task.FromResult(true),
            cancellationToken: ct,
            onSuccess: _ => gatedApplied = true);
        externalBusy = false;

        Assert.False(gatedResult.Executed);
        Assert.False(gatedResult.Canceled);
        Assert.False(gatedApplied);
        Assert.True(ModelEditorWorkflowCoordinator.ShouldRefreshAtomicFlagsUi(
            lifecycle.IsClosed,
            isDisposed: false,
            gatedResult.Executed,
            gatedResult.Canceled,
            gatedApplied));

        // 2. Canceled (Executed = true, Canceled = true) -> requires refresh while open.
        using var cancelSource = new System.Threading.CancellationTokenSource();
        cancelSource.Cancel();
        bool canceledApplied = false;
        var canceledResult = await coordinator.RunAsync(
            "Updating Atomic Flags",
            async (_, token) =>
            {
                token.ThrowIfCancellationRequested();
                await Task.Yield();
                return true;
            },
            cancellationToken: cancelSource.Token,
            onSuccess: _ => canceledApplied = true);

        Assert.True(canceledResult.Executed);
        Assert.True(canceledResult.Canceled);
        Assert.False(canceledApplied);
        Assert.True(ModelEditorWorkflowCoordinator.ShouldRefreshAtomicFlagsUi(
            lifecycle.IsClosed,
            isDisposed: false,
            canceledResult.Executed,
            canceledResult.Canceled,
            canceledApplied));

        // 3. Stale-unapplied (Executed = true, Canceled = false, onSuccess skipped) -> requires refresh while open.
        long generation = 1;
        long capturedGeneration = generation;
        bool staleApplied = false;
        var staleResult = await coordinator.RunAsync(
            "Updating Atomic Flags",
            (_, _) =>
            {
                generation++;
                return Task.FromResult(true);
            },
            cancellationToken: ct,
            onSuccess: _ =>
            {
                if (generation == capturedGeneration)
                    staleApplied = true;
            });

        Assert.True(staleResult.Executed);
        Assert.False(staleResult.Canceled);
        Assert.False(staleApplied);
        Assert.True(ModelEditorWorkflowCoordinator.ShouldRefreshAtomicFlagsUi(
            lifecycle.IsClosed,
            isDisposed: false,
            staleResult.Executed,
            staleResult.Canceled,
            staleApplied));

        // 4. Applied (Executed = true, Canceled = false, onSuccess applied) -> no refresh needed.
        long currentGeneration = generation;
        bool applied = false;
        var appliedResult = await coordinator.RunAsync(
            "Updating Atomic Flags",
            (_, _) => Task.FromResult(true),
            cancellationToken: ct,
            onSuccess: _ =>
            {
                if (generation == currentGeneration)
                    applied = true;
            });

        Assert.True(appliedResult.Executed);
        Assert.False(appliedResult.Canceled);
        Assert.True(applied);
        Assert.False(ModelEditorWorkflowCoordinator.ShouldRefreshAtomicFlagsUi(
            lifecycle.IsClosed,
            isDisposed: false,
            appliedResult.Executed,
            appliedResult.Canceled,
            applied));

        // 5. Closed / disposed -> never refresh even when unexecuted or unapplied.
        Assert.True(lifecycle.CompleteClose(cancelled: false));
        bool closedApplied = false;
        var closedResult = await coordinator.RunAsync(
            "Updating Atomic Flags",
            (_, _) => Task.FromResult(true),
            cancellationToken: ct,
            onSuccess: _ => closedApplied = true);

        Assert.False(closedResult.Executed);
        Assert.False(closedApplied);
        Assert.False(ModelEditorWorkflowCoordinator.ShouldRefreshAtomicFlagsUi(
            lifecycle.IsClosed,
            isDisposed: false,
            closedResult.Executed,
            closedResult.Canceled,
            closedApplied));
        Assert.False(ModelEditorWorkflowCoordinator.ShouldRefreshAtomicFlagsUi(
            isClosed: false,
            isDisposed: true,
            canceledResult.Executed,
            canceledResult.Canceled,
            canceledApplied));
    }

    private static byte[] CreateClumpBytes()
    {
        var atomic = new Atomic_0014
        {
            atomicStruct = new AtomicStruct_0001(0, 0, AtomicFlags.Render),
            atomicExtension = new Extension_0003(Array.Empty<RWSection>()),
        };

        var clump = new Clump_0010(
            new FrameList_000E(Array.Empty<Frame>(), Array.Empty<Extension_0003>()),
            new GeometryList_001A(Array.Empty<Geometry_000F>()),
            [atomic],
            new Extension_0003(Array.Empty<RWSection>()));

        return RenderWareModelSectionUtility.ExportSections([clump], new RWVersion(3, 5, 0, 0), treatStuffAsByteArray: false);
    }
}
