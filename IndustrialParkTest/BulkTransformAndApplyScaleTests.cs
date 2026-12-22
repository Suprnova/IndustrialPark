using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using SharpDX;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xunit;
using EvilAssetId = EvilHop.Common.AssetId;
using EvilCollisionTableAsset = EvilHop.Assets.CollisionTableAsset;
using EvilModelInfoAsset = EvilHop.Assets.ModelInfoAsset;
using EvilMovePointAsset = EvilHop.Assets.MovePointAsset;
using EvilSimpleObjectAsset = EvilHop.Assets.SimpleObjectAsset;
using EvilSoundInfoAsset = EvilHop.Assets.SoundInfoAsset;
using EvilTriggerAsset = EvilHop.Assets.TriggerAsset;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialParkTest;

public class BulkTransformAndApplyScaleTests
{
    private static Archive CreateHeadlessArchive()
    {
        var archive = new Archive(
            Platform.GameCube,
            GameVersion.BFBB,
            DateTime.UnixEpoch,
            "TEST",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: HeadlessArchiveHost.Instance);
        archive.AddLayer(LayerType.Default);
        return archive;
    }

    private static (
        AsyncOperationRunner Runner,
        ArchiveEditorTeardownCoordinator Teardown,
        ArchiveIoCoordinator IoCoordinator,
        AsyncProgressOperationHost Host) CreateWiredCoordinators(
        Action<bool> setHostUiEnabled = null,
        Func<string, bool, IAsyncProgressBar> createProgressBar = null,
        Action<string, Exception> onError = null)
    {
        var runner = new AsyncOperationRunner();
        ArchiveEditorTeardownCoordinator teardown = null;
        ArchiveIoCoordinator ioCoordinator = null;
        AsyncProgressOperationHost host = null;

        teardown = new ArchiveEditorTeardownCoordinator(
            hasActiveOperation: () => runner.HasActiveOperation || (host?.HasActiveGuardedOperation ?? false),
            cancelOperations: () =>
            {
                host?.Cancel();
                ioCoordinator?.Cancel();
                runner.Cancel();
            },
            cancelAndDrainAsync: ct => Task.WhenAll(
                runner.CancelAndDrainAsync(ct),
                host?.CancelAndDrainAsync(ct) ?? Task.CompletedTask),
            disposeUiResources: null,
            disposeArchiveAndSubscriptions: null,
            disposeCoordinators: null);

        ioCoordinator = new ArchiveIoCoordinator(
            sharedRunner: runner,
            isExternalBusy: () => teardown.IsClosing || (host?.HasActiveGuardedOperation ?? false));

        host = new AsyncProgressOperationHost(
            setUiEnabled: setHostUiEnabled,
            createProgressBar: createProgressBar,
            sharedRunner: runner,
            isExternalBusy: () => ioCoordinator.IsRunning || teardown.IsClosing,
            onError: onError);

        return (runner, teardown, ioCoordinator, host);
    }

    [Fact]
    public void ApplyScale_MaterializeCheckedAssetTypes_SurvivesSourceDisposalAndSkipsNullEntries()
    {
        Assert.Empty(ApplyScale.MaterializeCheckedAssetTypes(null));

        var source = new DisposableEnumerable(
        [
            new AssetTypeContainer(AssetType.MovePoint),
            new AssetTypeContainer(null),
            "ignored-non-container",
            new AssetTypeContainer(AssetType.Trigger),
        ]);

        IReadOnlyCollection<AssetType> materialized = ApplyScale.MaterializeCheckedAssetTypes(source);
        source.Dispose();

        Assert.Equal([AssetType.MovePoint, AssetType.Trigger], materialized.ToArray());
        // Re-enumerating after source disposal continues to succeed cleanly.
        Assert.Equal([AssetType.MovePoint, AssetType.Trigger], materialized.ToArray());
    }

    [Fact]
    public void ApplyScale_MaterializeCheckedAssetTypes_CheckedListBox_SurvivesControlDisposal()
    {
        RunOnSta(() =>
        {
            IReadOnlyCollection<AssetType> materialized;
            using (var checkedListBox = new CheckedListBox())
            {
                checkedListBox.Items.Add(new AssetTypeContainer(AssetType.MovePoint), isChecked: true);
                checkedListBox.Items.Add(new AssetTypeContainer(AssetType.Trigger), isChecked: false);
                checkedListBox.Items.Add(new AssetTypeContainer(AssetType.SimpleObject), isChecked: true);

                materialized = ApplyScale.MaterializeCheckedAssetTypes(checkedListBox.CheckedItems);
            }

            Assert.Equal([AssetType.MovePoint, AssetType.SimpleObject], materialized.ToArray());
            Assert.Equal(2, materialized.Count);
        });
    }

    [Fact]
    public void ApplyScale_SavedDefaults_IsolatedAcrossModesAndUpdatedOnlyOnOk()
    {
        RunOnSta(() =>
        {
            ApplyScale.ResetSavedValues();
            try
            {
                Assert.Equal(ApplyScale.DefaultScaleValue, ApplyScale.GetSavedValue(isRotation: false));
                Assert.Equal(ApplyScale.DefaultRotationValue, ApplyScale.GetSavedValue(isRotation: true));

                // Scale mode starts at (1, 1, 1); Cancel must not persist edits, OK updates only scale.
                using (var scaleDialog = new ApplyScale(hasAssets: false, isRotation: false))
                {
                    Assert.Equal((1m, 1m, 1m), scaleDialog.NumericValues);
                    Assert.Equal((ApplyScale.MinNumericValue, ApplyScale.MaxNumericValue), scaleDialog.NumericBounds);

                    scaleDialog.SetNumericValues(2m, 3m, 4m);
                    Assert.Null(scaleDialog.CompleteDialog(ok: false));
                    Assert.Equal(new Vector3(1f, 1f, 1f), ApplyScale.GetSavedValue(isRotation: false));
                    Assert.Equal(new Vector3(0f, 0f, 0f), ApplyScale.GetSavedValue(isRotation: true));

                    Assert.Equal(new Vector3(2f, 3f, 4f), scaleDialog.CompleteDialog(ok: true));
                    Assert.Equal(new Vector3(2f, 3f, 4f), ApplyScale.GetSavedValue(isRotation: false));
                    Assert.Equal(new Vector3(0f, 0f, 0f), ApplyScale.GetSavedValue(isRotation: true));
                }

                // Opening rotation mode must not overwrite saved scale default; Cancel leaves both unchanged.
                using (var rotationDialog = new ApplyScale(hasAssets: false, isRotation: true))
                {
                    Assert.Equal((0m, 0m, 0m), rotationDialog.NumericValues);
                    Assert.Equal(new Vector3(2f, 3f, 4f), ApplyScale.GetSavedValue(isRotation: false));

                    rotationDialog.SetNumericValues(45m, 90m, 180m);
                    Assert.Null(rotationDialog.CompleteDialog(ok: false));
                    Assert.Equal(new Vector3(0f, 0f, 0f), ApplyScale.GetSavedValue(isRotation: true));
                    Assert.Equal(new Vector3(2f, 3f, 4f), ApplyScale.GetSavedValue(isRotation: false));

                    Assert.Equal(new Vector3(45f, 90f, 180f), rotationDialog.CompleteDialog(ok: true));
                    Assert.Equal(new Vector3(45f, 90f, 180f), ApplyScale.GetSavedValue(isRotation: true));
                    Assert.Equal(new Vector3(2f, 3f, 4f), ApplyScale.GetSavedValue(isRotation: false));
                }

                // Reopening scale mode restores the saved scale default, unaffected by rotation mode.
                using (var reopenedScale = new ApplyScale(hasAssets: false, isRotation: false))
                {
                    Assert.Equal((2m, 3m, 4m), reopenedScale.NumericValues);
                }

                // Scale-with-assets mode shares the scale default and updates it only on OK.
                using (var assetsDialog = new ApplyScale([new AssetTypeContainer(AssetType.MovePoint)]))
                {
                    Assert.Equal((2m, 3m, 4m), assetsDialog.NumericValues);
                    assetsDialog.SetNumericValues(5m, 6m, 7m);
                    Assert.Null(assetsDialog.CompleteDialog(ok: false));
                    Assert.Equal(new Vector3(2f, 3f, 4f), ApplyScale.GetSavedValue(isRotation: false));

                    Assert.Equal(new Vector3(5f, 6f, 7f), assetsDialog.CompleteDialog(ok: true));
                    Assert.Equal(new Vector3(5f, 6f, 7f), ApplyScale.GetSavedValue(isRotation: false));
                    Assert.Equal(new Vector3(45f, 90f, 180f), ApplyScale.GetSavedValue(isRotation: true));
                }
            }
            finally
            {
                ApplyScale.ResetSavedValues();
            }
        });
    }

    [Fact]
    public void ApplyScale_SanitizeComponent_ClampsBoundsRoundtripsAndFallsBackOnNonFinite()
    {
        // Symmetric bounds roundtrip safely through float without overflowing decimal.
        float minAsFloat = (float)ApplyScale.MinNumericValue;
        float maxAsFloat = (float)ApplyScale.MaxNumericValue;
        Assert.Equal(ApplyScale.MinNumericValue, ApplyScale.SanitizeComponent(minAsFloat, isRotation: false));
        Assert.Equal(ApplyScale.MaxNumericValue, ApplyScale.SanitizeComponent(maxAsFloat, isRotation: false));
        Assert.Equal(ApplyScale.MinNumericValue, ApplyScale.SanitizeComponent(minAsFloat, isRotation: true));
        Assert.Equal(ApplyScale.MaxNumericValue, ApplyScale.SanitizeComponent(maxAsFloat, isRotation: true));

        // Values rounding slightly past bounds or exceeding decimal limits clamp cleanly.
        Assert.Equal(ApplyScale.MaxNumericValue, ApplyScale.SanitizeComponent(MathF.BitIncrement(maxAsFloat), isRotation: false));
        Assert.Equal(ApplyScale.MinNumericValue, ApplyScale.SanitizeComponent(MathF.BitDecrement(minAsFloat), isRotation: false));
        Assert.Equal(ApplyScale.MaxNumericValue, ApplyScale.SanitizeComponent((float)decimal.MaxValue, isRotation: false));
        Assert.Equal(ApplyScale.MinNumericValue, ApplyScale.SanitizeComponent((float)decimal.MinValue, isRotation: false));
        Assert.Equal(ApplyScale.MaxNumericValue, ApplyScale.SanitizeComponent(float.MaxValue, isRotation: true));
        Assert.Equal(ApplyScale.MinNumericValue, ApplyScale.SanitizeComponent(float.MinValue, isRotation: true));

        // Non-finite inputs fall back to the mode default (1m for scale, 0m for rotation).
        Assert.Equal(1m, ApplyScale.SanitizeComponent(float.NaN, isRotation: false));
        Assert.Equal(1m, ApplyScale.SanitizeComponent(float.PositiveInfinity, isRotation: false));
        Assert.Equal(1m, ApplyScale.SanitizeComponent(float.NegativeInfinity, isRotation: false));
        Assert.Equal(0m, ApplyScale.SanitizeComponent(float.NaN, isRotation: true));
        Assert.Equal(0m, ApplyScale.SanitizeComponent(float.PositiveInfinity, isRotation: true));
        Assert.Equal(0m, ApplyScale.SanitizeComponent(float.NegativeInfinity, isRotation: true));

        // Normal values and negative zero convert cleanly.
        Assert.Equal(2.5m, ApplyScale.SanitizeComponent(2.5f, isRotation: false));
        Assert.Equal(-45.25m, ApplyScale.SanitizeComponent(-45.25f, isRotation: true));
        Assert.Equal(0m, ApplyScale.SanitizeComponent(-0f, isRotation: false));
    }

    [Fact]
    public void ApplyScale_DialogOpen_SanitizesExtremeAndNonFiniteSavedDefaultsWithoutThrowing()
    {
        RunOnSta(() =>
        {
            ApplyScale.ResetSavedValues();
            try
            {
                ApplyScale.SetSavedValue(isRotation: false, new Vector3((float)decimal.MaxValue, float.NaN, float.NegativeInfinity));
                using (var scaleDialog = new ApplyScale(hasAssets: false, isRotation: false))
                {
                    Assert.Equal((ApplyScale.MaxNumericValue, 1m, 1m), scaleDialog.NumericValues);
                }

                ApplyScale.SetSavedValue(isRotation: true, new Vector3((float)decimal.MinValue, float.PositiveInfinity, float.NaN));
                using (var rotationDialog = new ApplyScale(hasAssets: false, isRotation: true))
                {
                    Assert.Equal((ApplyScale.MinNumericValue, 0m, 0m), rotationDialog.NumericValues);
                }

                // Boundary values survive OK -> float -> reopen -> decimal roundtrip and guard zero inverse label.
                using (var boundaryDialog = new ApplyScale(hasAssets: false, isRotation: false))
                {
                    boundaryDialog.SetNumericValues(ApplyScale.MaxNumericValue, ApplyScale.MinNumericValue, 0m);
                    Assert.Equal(
                        $"To inverse: [{1.0 / (float)ApplyScale.MaxNumericValue}, {1.0 / (float)ApplyScale.MinNumericValue}, N/A]",
                        boundaryDialog.InverseLabelText);
                    Assert.NotNull(boundaryDialog.CompleteDialog(ok: true));
                }

                using (var reopened = new ApplyScale(hasAssets: false, isRotation: false))
                {
                    Assert.Equal((ApplyScale.MaxNumericValue, ApplyScale.MinNumericValue, 0m), reopened.NumericValues);
                    Assert.Equal(
                        $"To inverse: [{1.0 / (float)ApplyScale.MaxNumericValue}, {1.0 / (float)ApplyScale.MinNumericValue}, N/A]",
                        reopened.InverseLabelText);
                }
            }
            finally
            {
                ApplyScale.ResetSavedValues();
            }
        });
    }

    [Fact]
    public void ApplyScale_FormatInverseLabel_HandlesZeroNegativeZeroAndNonFiniteComponents()
    {
        Assert.Equal(
            $"To inverse: [{1.0 / 2f}, {1.0 / 4f}, {1.0 / -0.5f}]",
            ApplyScale.FormatInverseLabel(new Vector3(2f, 4f, -0.5f)));

        Assert.Equal(
            $"To inverse: [N/A, N/A, {1.0 / 2f}]",
            ApplyScale.FormatInverseLabel(new Vector3(0f, -0f, 2f)));

        Assert.Equal(
            "To inverse: [N/A, N/A, N/A]",
            ApplyScale.FormatInverseLabel(new Vector3(float.NaN, float.PositiveInfinity, float.NegativeInfinity)));

        Assert.Equal(
            "To inverse: [N/A, N/A, N/A]",
            ApplyScale.FormatInverseLabel(Vector3.Zero));
    }

    [Fact]
    public void ArchiveModelTransformer_ApplyScale_EnumeratesAssetTypesOnceAndScalesOnlyMatchingHosts()
    {
        var archive = CreateHeadlessArchive();
        try
        {
            var mvpt1 = new EvilMovePointAsset { Id = new EvilAssetId(0x61000001u), Name = "MVPT_1", Position = new NumVector3(1f, 2f, 3f) };
            var mvpt2 = new EvilMovePointAsset { Id = new EvilAssetId(0x61000002u), Name = "MVPT_2", Position = new NumVector3(4f, 5f, 6f) };
            var mvpt3 = new EvilMovePointAsset { Id = new EvilAssetId(0x61000003u), Name = "MVPT_3", Position = new NumVector3(-2f, 0f, 1f) };
            var trig1 = new EvilTriggerAsset { Id = new EvilAssetId(0x61000004u), Name = "TRIG_1", Kind = EvilTriggerAsset.Shape.Box, Position = new NumVector3(10f, 20f, 30f) };
            var trig2 = new EvilTriggerAsset { Id = new EvilAssetId(0x61000005u), Name = "TRIG_2", Kind = EvilTriggerAsset.Shape.Box, Position = new NumVector3(5f, 5f, 5f) };

            archive.AddNewAssetHost(AssetHost.FromEvilHop(mvpt1, GameVersion.BFBB, Platform.GameCube), 0);
            archive.AddNewAssetHost(AssetHost.FromEvilHop(mvpt2, GameVersion.BFBB, Platform.GameCube), 0);
            archive.AddNewAssetHost(AssetHost.FromEvilHop(mvpt3, GameVersion.BFBB, Platform.GameCube), 0);
            archive.AddNewAssetHost(AssetHost.FromEvilHop(trig1, GameVersion.BFBB, Platform.GameCube), 0);
            archive.AddNewAssetHost(AssetHost.FromEvilHop(trig2, GameVersion.BFBB, Platform.GameCube), 0);

            var singleUseFilter = new SingleEnumerationAssetTypes([AssetType.MovePoint]);

            List<AssetHost> mutated = ArchiveModelTransformer.ApplyScale(
                archive,
                new Vector3(2f, 3f, 4f),
                assetTypes: singleUseFilter,
                host: HeadlessArchiveHost.Instance);

            Assert.Equal(1, singleUseFilter.EnumerationCount);
            Assert.Equal(3, mutated.Count);
            Assert.All(mutated, h => Assert.Equal(AssetType.MovePoint, h.AssetType));

            Assert.Equal(new NumVector3(2f, 6f, 12f), mvpt1.Position);
            Assert.Equal(new NumVector3(8f, 15f, 24f), mvpt2.Position);
            Assert.Equal(new NumVector3(-4f, 0f, 4f), mvpt3.Position);

            // Non-matching triggers remain unchanged.
            Assert.Equal(new NumVector3(10f, 20f, 30f), trig1.Position);
            Assert.Equal(new NumVector3(5f, 5f, 5f), trig2.Position);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void ArchiveModelTransformer_ApplyScale_PreservesUnitScaleNullFilterAndEmptyFilterDefaults()
    {
        var archive = CreateHeadlessArchive();
        try
        {
            var mvpt = new EvilMovePointAsset { Id = new EvilAssetId(0x62000001u), Name = "MVPT_DEFAULT", Position = new NumVector3(2f, 4f, 6f) };
            archive.AddNewAssetHost(AssetHost.FromEvilHop(mvpt, GameVersion.BFBB, Platform.GameCube), 0);

            // Unit scale (1, 1, 1) exits early without mutating or enumerating assetTypes.
            var unitFilter = new SingleEnumerationAssetTypes([AssetType.MovePoint]);
            List<AssetHost> unitMutated = ArchiveModelTransformer.ApplyScale(
                archive,
                Vector3.One,
                assetTypes: unitFilter,
                host: HeadlessArchiveHost.Instance);

            Assert.Empty(unitMutated);
            Assert.Equal(0, unitFilter.EnumerationCount);
            Assert.Equal(new NumVector3(2f, 4f, 6f), mvpt.Position);

            // Empty assetTypes filter returns empty without mutating.
            List<AssetHost> emptyMutated = ArchiveModelTransformer.ApplyScale(
                archive,
                new Vector3(2f, 2f, 2f),
                assetTypes: Array.Empty<AssetType>(),
                host: HeadlessArchiveHost.Instance);

            Assert.Empty(emptyMutated);
            Assert.Equal(new NumVector3(2f, 4f, 6f), mvpt.Position);

            // Null assetTypes scales all scalable hosts.
            List<AssetHost> allMutated = ArchiveModelTransformer.ApplyScale(
                archive,
                new Vector3(2f, 2f, 2f),
                assetTypes: null,
                host: HeadlessArchiveHost.Instance);

            Assert.Single(allMutated);
            Assert.Equal(new NumVector3(4f, 8f, 12f), mvpt.Position);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void ArchiveModelTransformer_ApplyScale_NotifyPerHostControlsPerHostCallbacks()
    {
        var archive = CreateHeadlessArchive();
        var subscriptions = new Dictionary<AssetHost, Action>(ReferenceEqualityComparer.Instance);
        try
        {
            var hosts = new List<AssetHost>();
            for (int i = 0; i < 5; i++)
            {
                var mvpt = new AssetMVPT($"MVPT_BATCH_{i}", new Vector3(i + 1, 1f, 1f), GameVersion.BFBB, AssetTemplate.MovePoint);
                archive.AddNewAsset(mvpt, 0);
                hosts.Add(archive.GetHost(mvpt.assetID));
            }

            int perHostCallbacks = 0;
            foreach (var host in hosts)
                ArchiveEditor.TrackHostPropertySubscription(subscriptions, host, (_, _) => perHostCallbacks++);

            List<AssetHost> batchedMutated = ArchiveModelTransformer.ApplyScale(
                archive,
                new Vector3(2f, 2f, 2f),
                host: HeadlessArchiveHost.Instance,
                notifyPerHost: false);

            Assert.Equal(5, batchedMutated.Count);
            Assert.Equal(0, perHostCallbacks);

            // Default notifyPerHost: true preserves existing per-host notification behavior.
            List<AssetHost> defaultMutated = ArchiveModelTransformer.ApplyScale(
                archive,
                new Vector3(2f, 2f, 2f),
                host: HeadlessArchiveHost.Instance);

            Assert.Equal(5, defaultMutated.Count);
            Assert.Equal(5, perHostCallbacks);
        }
        finally
        {
            ArchiveEditor.ClearHostPropertySubscriptions(subscriptions);
            archive.Dispose();
        }
    }

    [Fact]
    public async Task BulkTransformCoordinator_ApplyScaleAsync_CommitsOnceInsideSingleTransactionAndRecalculatesOnce()
    {
        var archive = CreateHeadlessArchive();
        try
        {
            for (int i = 0; i < 4; i++)
                archive.AddNewAsset(new AssetMVPT($"MVPT_COORD_{i}", new Vector3(1f, 2f, 3f), GameVersion.BFBB, AssetTemplate.MovePoint), 0);

            var uiTransitions = new List<bool>();
            var events = new List<string>();
            var (runner, teardown, ioCoordinator, host) = CreateWiredCoordinators(
                setHostUiEnabled: enabled => uiTransitions.Add(enabled));

            using (runner)
            using (ioCoordinator)
            using (host)
            {
                var coordinator = new ArchiveEditorBulkTransformCoordinator(
                    asyncOperationHost: host,
                    isIoRunning: () => ioCoordinator.IsRunning,
                    isDisposed: () => false,
                    isDisposing: () => false,
                    isClosing: () => teardown.IsClosing,
                    getCurrentArchive: () => archive,
                    beginTransactionScope: () =>
                    {
                        events.Add("begin-tx");
                        return new ActionDisposable(() => events.Add("end-tx"));
                    });

                AsyncOperationOutcome<bool> outcome = await coordinator.ApplyScaleAsync(
                    promptScale: _ =>
                    {
                        events.Add("prompt");
                        return new ApplyScaleRequest(
                            new Vector3(2f, 2f, 2f),
                            [AssetType.MovePoint],
                            BakeEntityUnproportionalScales: true,
                            BakeNpcVilScales: false);
                    },
                    captureSnapshot: (targetArchive, request) =>
                    {
                        events.Add("capture");
                        return ArchiveModelTransformer.CaptureApplyScaleSnapshot(
                            targetArchive,
                            request.Scale,
                            request.AssetTypes,
                            request.BakeEntityUnproportionalScales,
                            request.BakeNpcVilScales,
                            host: HeadlessArchiveHost.Instance);
                    },
                    prepareScale: snapshot =>
                    {
                        events.Add("prepare");
                        return ArchiveModelTransformer.PrepareApplyScale(snapshot);
                    },
                    applyPreparedScale: (targetArchive, prepared) =>
                    {
                        events.Add("apply");
                        return ArchiveModelTransformer.ApplyPreparedScale(targetArchive, prepared, notifyPerHost: false);
                    },
                    commitAssetPropertyChanges: mutatedHosts => events.Add($"commit:{mutatedHosts.Count}"),
                    recalculateAllMatrices: () => events.Add("recalculate"));

                Assert.True(outcome.Succeeded);
                Assert.True(outcome.Result);
                Assert.Equal(["prompt", "capture", "prepare", "begin-tx", "apply", "commit:4", "end-tx", "recalculate"], events);
                Assert.Equal([false, true], uiTransitions);
            }
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public async Task BulkTransformCoordinator_ApplyScaleAsync_CanceledOrUnitScale_SkipsCommitAndRecalculate()
    {
        var archive = CreateHeadlessArchive();
        try
        {
            archive.AddNewAsset(new AssetMVPT("MVPT_SKIP", new Vector3(1f, 2f, 3f), GameVersion.BFBB, AssetTemplate.MovePoint), 0);

            var (runner, teardown, ioCoordinator, host) = CreateWiredCoordinators();
            using (runner)
            using (ioCoordinator)
            using (host)
            {
                int transactions = 0;
                int commits = 0;
                int recalculates = 0;
                int applyCalls = 0;

                var coordinator = new ArchiveEditorBulkTransformCoordinator(
                    asyncOperationHost: host,
                    isIoRunning: () => ioCoordinator.IsRunning,
                    isDisposed: () => false,
                    isDisposing: () => false,
                    isClosing: () => teardown.IsClosing,
                    getCurrentArchive: () => archive,
                    beginTransactionScope: () =>
                    {
                        transactions++;
                        return new ActionDisposable(() => { });
                    });

                // Canceled dialog
                AsyncOperationOutcome<bool> canceled = await coordinator.ApplyScaleAsync(
                    promptScale: _ => null,
                    captureSnapshot: (_, _) => { applyCalls++; return 0; },
                    prepareScale: s => s,
                    applyPreparedScale: (_, _) => { applyCalls++; return []; },
                    commitAssetPropertyChanges: _ => commits++,
                    recalculateAllMatrices: () => recalculates++);

                Assert.True(canceled.Succeeded);
                Assert.False(canceled.Result);
                Assert.Equal(0, transactions);
                Assert.Equal(0, applyCalls);
                Assert.Equal(0, commits);
                Assert.Equal(0, recalculates);

                // Unit scale (1, 1, 1)
                AsyncOperationOutcome<bool> unitScale = await coordinator.ApplyScaleAsync(
                    promptScale: _ => new ApplyScaleRequest(Vector3.One, [AssetType.MovePoint], true, false),
                    captureSnapshot: (targetArchive, request) => ArchiveModelTransformer.CaptureApplyScaleSnapshot(
                        targetArchive,
                        request.Scale,
                        request.AssetTypes,
                        host: HeadlessArchiveHost.Instance),
                    prepareScale: ArchiveModelTransformer.PrepareApplyScale,
                    applyPreparedScale: (targetArchive, prepared) =>
                    {
                        applyCalls++;
                        return ArchiveModelTransformer.ApplyPreparedScale(targetArchive, prepared, notifyPerHost: false);
                    },
                    commitAssetPropertyChanges: _ => commits++,
                    recalculateAllMatrices: () => recalculates++);

                Assert.True(unitScale.Succeeded);
                Assert.True(unitScale.Result);
                Assert.Equal(1, transactions);
                Assert.Equal(1, applyCalls);
                Assert.Equal(0, commits);
                Assert.Equal(0, recalculates);
            }
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Theory]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, false, true, false)]
    [InlineData(false, false, false, true)]
    public async Task BulkTransformCoordinator_RejectsWhenArchiveNullOrEditorUnavailable(
        bool nullArchive,
        bool isDisposed,
        bool isDisposing,
        bool isClosing)
    {
        var archive = CreateHeadlessArchive();
        try
        {
            var (runner, _, ioCoordinator, host) = CreateWiredCoordinators();

            using (runner)
            using (ioCoordinator)
            using (host)
            {
                int callbacks = 0;
                var coordinator = new ArchiveEditorBulkTransformCoordinator(
                    asyncOperationHost: host,
                    isIoRunning: () => ioCoordinator.IsRunning,
                    isDisposed: () => isDisposed,
                    isDisposing: () => isDisposing,
                    isClosing: () => isClosing,
                    getCurrentArchive: () => nullArchive ? null : archive,
                    beginTransactionScope: () =>
                    {
                        callbacks++;
                        return new ActionDisposable(() => { });
                    });

                AsyncOperationOutcome<bool> scaleOutcome = await coordinator.ApplyScaleAsync(
                    promptScale: _ => { callbacks++; return new ApplyScaleRequest(new Vector3(2f), [AssetType.MovePoint], true, false); },
                    captureSnapshot: (_, _) => { callbacks++; return 0; },
                    prepareScale: s => { callbacks++; return s; },
                    applyPreparedScale: (_, _) => { callbacks++; return []; },
                    commitAssetPropertyChanges: _ => callbacks++,
                    recalculateAllMatrices: () => callbacks++);

                AsyncOperationOutcome<bool> convertOutcome = await coordinator.ConvertArchiveAsync(
                    promptArchiveHeader: _ => { callbacks++; return new ArchiveHeaderEditResult(Platform.PlayStation2, GameVersion.BFBB, DateTime.UnixEpoch, "TEST"); },
                    captureSnapshot: (_, _) => { callbacks++; return 0; },
                    prepareConversion: s => { callbacks++; return s; },
                    applyPreparedConversion: (_, _) => { callbacks++; return Array.Empty<string>(); },
                    onConverted: (_, _) => callbacks++);

                AsyncOperationOutcome<bool> mergeOutcome = await coordinator.MergeSimilarAssetsAsync(
                    captureSnapshot: _ => { callbacks++; return 0; },
                    prepareMerge: s => { callbacks++; return s; },
                    applyPreparedMerge: (_, _) => callbacks++);

                Assert.False(scaleOutcome.Executed);
                Assert.False(convertOutcome.Executed);
                Assert.False(mergeOutcome.Executed);
                Assert.Equal(0, callbacks);
            }
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public async Task BulkTransformCoordinator_RejectsWhenIoCoordinatorOrAsyncHostIsRunning()
    {
        var archive = CreateHeadlessArchive();
        try
        {
            var (runner, teardown, ioCoordinator, host) = CreateWiredCoordinators();

            using (runner)
            using (ioCoordinator)
            using (host)
            {
                int callbacks = 0;
                var coordinator = new ArchiveEditorBulkTransformCoordinator(
                    asyncOperationHost: host,
                    isIoRunning: () => ioCoordinator.IsRunning,
                    isDisposed: () => false,
                    isDisposing: () => false,
                    isClosing: () => teardown.IsClosing,
                    getCurrentArchive: () => archive,
                    beginTransactionScope: () =>
                    {
                        callbacks++;
                        return new ActionDisposable(() => { });
                    });

                // 1) Block while ioCoordinator is running.
                var ioStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var ioRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Task<ArchiveIoOutcome<bool>> ioTask = ioCoordinator.RunAsync(
                    "Active Save",
                    async (_, _) =>
                    {
                        ioStarted.TrySetResult();
                        await ioRelease.Task;
                    },
                    cancellationToken: TestContext.Current.CancellationToken);

                await ioStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

                Assert.False((await coordinator.ApplyScaleAsync(
                    _ => { callbacks++; return null; },
                    (_, _) => { callbacks++; return 0; },
                    s => { callbacks++; return s; },
                    (_, _) => { callbacks++; return []; },
                    _ => callbacks++)).Executed);
                Assert.False((await coordinator.ConvertArchiveAsync(
                    _ => { callbacks++; return null; },
                    (_, _) => { callbacks++; return 0; },
                    s => { callbacks++; return s; },
                    (_, _) => { callbacks++; return Array.Empty<string>(); },
                    (_, _) => callbacks++)).Executed);
                Assert.False((await coordinator.MergeSimilarAssetsAsync(
                    _ => { callbacks++; return 0; },
                    s => { callbacks++; return s; },
                    (_, _) => callbacks++)).Executed);
                Assert.Equal(0, callbacks);

                ioRelease.TrySetResult();
                await ioTask;

                // 2) Block while asyncOperationHost is running.
                var hostStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var hostRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Task<AsyncOperationOutcome<bool>> hostTask = host.RunGuardedAsync(async () =>
                {
                    hostStarted.TrySetResult();
                    await hostRelease.Task;
                });

                await hostStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

                Assert.False((await coordinator.ApplyScaleAsync(
                    _ => { callbacks++; return null; },
                    (_, _) => { callbacks++; return 0; },
                    s => { callbacks++; return s; },
                    (_, _) => { callbacks++; return []; },
                    _ => callbacks++)).Executed);
                Assert.False((await coordinator.ConvertArchiveAsync(
                    _ => { callbacks++; return null; },
                    (_, _) => { callbacks++; return 0; },
                    s => { callbacks++; return s; },
                    (_, _) => { callbacks++; return Array.Empty<string>(); },
                    (_, _) => callbacks++)).Executed);
                Assert.False((await coordinator.MergeSimilarAssetsAsync(
                    _ => { callbacks++; return 0; },
                    s => { callbacks++; return s; },
                    (_, _) => callbacks++)).Executed);
                Assert.Equal(0, callbacks);

                hostRelease.TrySetResult();
                await hostTask;
            }
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public async Task BulkTransformCoordinator_AbortsWhenArchiveSwappedOrClosedWhileDialogOpen()
    {
        var archiveA = CreateHeadlessArchive();
        var archiveB = CreateHeadlessArchive();
        try
        {
            var (runner, teardown, ioCoordinator, host) = CreateWiredCoordinators();

            using (runner)
            using (ioCoordinator)
            using (host)
            {
                Archive currentArchive = archiveA;
                int mutations = 0;
                int commits = 0;
                int recalculates = 0;
                int onConvertedCalls = 0;

                var coordinator = new ArchiveEditorBulkTransformCoordinator(
                    asyncOperationHost: host,
                    isIoRunning: () => ioCoordinator.IsRunning,
                    isDisposed: () => false,
                    isDisposing: () => false,
                    isClosing: () => teardown.IsClosing,
                    getCurrentArchive: () => currentArchive,
                    beginTransactionScope: () => new ActionDisposable(() => { }));

                // ApplyScale: archive swapped while dialog is open -> no mutation or commit.
                AsyncOperationOutcome<bool> swappedScale = await coordinator.ApplyScaleAsync(
                    promptScale: _ =>
                    {
                        currentArchive = archiveB;
                        return new ApplyScaleRequest(new Vector3(2f), [AssetType.MovePoint], true, false);
                    },
                    captureSnapshot: (_, _) => { mutations++; return 0; },
                    prepareScale: s => { mutations++; return s; },
                    applyPreparedScale: (_, _) => { mutations++; return []; },
                    commitAssetPropertyChanges: _ => commits++,
                    recalculateAllMatrices: () => recalculates++);

                Assert.True(swappedScale.Succeeded);
                Assert.False(swappedScale.Result);
                Assert.Equal(0, mutations);
                Assert.Equal(0, commits);
                Assert.Equal(0, recalculates);

                // ApplyScale: archive closed (set to null) while dialog is open -> no mutation or commit.
                currentArchive = archiveA;
                AsyncOperationOutcome<bool> closedScale = await coordinator.ApplyScaleAsync(
                    promptScale: _ =>
                    {
                        currentArchive = null;
                        return new ApplyScaleRequest(new Vector3(2f), [AssetType.MovePoint], true, false);
                    },
                    captureSnapshot: (_, _) => { mutations++; return 0; },
                    prepareScale: s => { mutations++; return s; },
                    applyPreparedScale: (_, _) => { mutations++; return []; },
                    commitAssetPropertyChanges: _ => commits++,
                    recalculateAllMatrices: () => recalculates++);

                Assert.True(closedScale.Succeeded);
                Assert.False(closedScale.Result);
                Assert.Equal(0, mutations);
                Assert.Equal(0, commits);
                Assert.Equal(0, recalculates);

                // ConvertArchive: archive swapped while convert dialog is open -> no prepare, no commit, no onConverted.
                currentArchive = archiveA;
                AsyncOperationOutcome<bool> swappedConvert = await coordinator.ConvertArchiveAsync(
                    promptArchiveHeader: _ =>
                    {
                        currentArchive = archiveB;
                        return new ArchiveHeaderEditResult(Platform.PlayStation2, GameVersion.BFBB, DateTime.UnixEpoch, "TEST");
                    },
                    captureSnapshot: (_, _) => { mutations++; return 0; },
                    prepareConversion: s => { mutations++; return s; },
                    applyPreparedConversion: (_, _) => { mutations++; return ["UNCONVERTABLE"]; },
                    onConverted: (_, _) => onConvertedCalls++);

                Assert.True(swappedConvert.Succeeded);
                Assert.False(swappedConvert.Result);
                Assert.Equal(0, mutations);
                Assert.Equal(0, onConvertedCalls);
            }
        }
        finally
        {
            archiveA.Dispose();
            archiveB.Dispose();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BulkTransformCoordinator_ApplyScaleAsync_AbortsWithoutCapturingSnapshot_WhenBusyStartsDuringPromptScale(
        bool useIoBusy)
    {
        var archive = CreateHeadlessArchive();
        var (runner, teardown, ioCoordinator, host) = CreateWiredCoordinators();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task busyTask = null;
        try
        {
            using (runner)
            using (ioCoordinator)
            using (host)
            {
                bool isIoBusy = false;
                int captureCalls = 0;
                int prepareCalls = 0;
                int applyCalls = 0;
                int commitCalls = 0;
                int recalculateCalls = 0;

                var coordinator = new ArchiveEditorBulkTransformCoordinator(
                    asyncOperationHost: host,
                    isIoRunning: () => isIoBusy || ioCoordinator.IsRunning,
                    isDisposed: () => false,
                    isDisposing: () => false,
                    isClosing: () => teardown.IsClosing,
                    getCurrentArchive: () => archive,
                    beginTransactionScope: () => new ActionDisposable(() => { }));

                AsyncOperationOutcome<bool> outcome = await coordinator.ApplyScaleAsync(
                    promptScale: _ =>
                    {
                        if (useIoBusy)
                            isIoBusy = true;
                        else
                            busyTask = host.RunGuardedAsync(() => gate.Task);

                        return new ApplyScaleRequest(new Vector3(2f), [AssetType.MovePoint], true, false);
                    },
                    captureSnapshot: (_, _) => { captureCalls++; return 0; },
                    prepareScale: s => { prepareCalls++; return s; },
                    applyPreparedScale: (_, _) => { applyCalls++; return []; },
                    commitAssetPropertyChanges: _ => commitCalls++,
                    recalculateAllMatrices: () => recalculateCalls++);

                Assert.True(outcome.Succeeded);
                Assert.False(outcome.Result);
                Assert.Equal(0, captureCalls);
                Assert.Equal(0, prepareCalls);
                Assert.Equal(0, applyCalls);
                Assert.Equal(0, commitCalls);
                Assert.Equal(0, recalculateCalls);

                gate.TrySetResult();
                if (busyTask != null)
                    await busyTask;
            }
        }
        finally
        {
            gate.TrySetResult();
            archive.Dispose();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BulkTransformCoordinator_ConvertArchiveAsync_AbortsWithoutCapturingSnapshot_WhenBusyStartsDuringPromptArchiveHeader(
        bool useIoBusy)
    {
        var archive = CreateHeadlessArchive();
        var (runner, teardown, ioCoordinator, host) = CreateWiredCoordinators();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task busyTask = null;
        try
        {
            using (runner)
            using (ioCoordinator)
            using (host)
            {
                bool isIoBusy = false;
                int captureCalls = 0;
                int prepareCalls = 0;
                int applyCalls = 0;
                int onConvertedCalls = 0;

                var coordinator = new ArchiveEditorBulkTransformCoordinator(
                    asyncOperationHost: host,
                    isIoRunning: () => isIoBusy || ioCoordinator.IsRunning,
                    isDisposed: () => false,
                    isDisposing: () => false,
                    isClosing: () => teardown.IsClosing,
                    getCurrentArchive: () => archive,
                    beginTransactionScope: () => new ActionDisposable(() => { }));

                AsyncOperationOutcome<bool> outcome = await coordinator.ConvertArchiveAsync(
                    promptArchiveHeader: _ =>
                    {
                        if (useIoBusy)
                            isIoBusy = true;
                        else
                            busyTask = host.RunGuardedAsync(() => gate.Task);

                        return new ArchiveHeaderEditResult(Platform.PlayStation2, GameVersion.BFBB, DateTime.UnixEpoch, "TEST");
                    },
                    captureSnapshot: (_, _) => { captureCalls++; return 0; },
                    prepareConversion: s => { prepareCalls++; return s; },
                    applyPreparedConversion: (_, _) => { applyCalls++; return Array.Empty<string>(); },
                    onConverted: (_, _) => onConvertedCalls++);

                Assert.True(outcome.Succeeded);
                Assert.False(outcome.Result);
                Assert.Equal(0, captureCalls);
                Assert.Equal(0, prepareCalls);
                Assert.Equal(0, applyCalls);
                Assert.Equal(0, onConvertedCalls);

                gate.TrySetResult();
                if (busyTask != null)
                    await busyTask;
            }
        }
        finally
        {
            gate.TrySetResult();
            archive.Dispose();
        }
    }

    [Fact]
    public void ArchiveEditor_BatchedApplyScale_NotifiesArchiveStateOncePerBatch()
    {
        RunOnSta(() =>
        {
            using var archiveEditor = new ArchiveEditor(null, null)
            {
                archive = CreateHeadlessArchive(),
            };
            _ = archiveEditor.Handle;
            try
            {
                for (int i = 0; i < 5; i++)
                {
                    var mvpt = new AssetMVPT($"MVPT_UI_{i}", new Vector3(i + 1, 2f, 3f), GameVersion.BFBB, AssetTemplate.MovePoint);
                    archiveEditor.archive.AddNewAsset(mvpt, 0);
                }

                int stateChangedCount = 0;
                archiveEditor.ArchiveStateChanged += _ => stateChangedCount++;

                List<AssetHost> mutatedHosts = ArchiveModelTransformer.ApplyScale(
                    archiveEditor.archive,
                    new Vector3(2f, 2f, 2f),
                    assetTypes: [AssetType.MovePoint],
                    host: HeadlessArchiveHost.Instance,
                    notifyPerHost: false);

                Assert.Equal(5, mutatedHosts.Count);
                Assert.Equal(0, stateChangedCount);

                archiveEditor.CommitAssetPropertyChanges(mutatedHosts, hard: false);

                // CommitAssetPropertyChanges refreshes referenced transforms, ListView, and state once for the entire batch.
                Assert.Equal(1, stateChangedCount);
            }
            finally
            {
                archiveEditor.archive?.Dispose();
                archiveEditor.archive = null;
            }
        });
    }

    [Fact]
    public async Task BulkTransformCoordinator_ApplyScaleAsync_RunsTransformOffUiThreadAndKeepsPromptCommitRecalculateOnUiThread()
    {
        await RunOnSingleThreadSyncContextAsync(async uiThreadId =>
        {
            var archive = CreateHeadlessArchive();
            try
            {
                archive.AddNewAsset(new AssetMVPT("MVPT_BG", new Vector3(1f, 2f, 3f), GameVersion.BFBB, AssetTemplate.MovePoint), 0);

                var stepThreads = new List<(string Step, int ThreadId)>();
                FakeBulkProgressBar createdBar = null;
                var (runner, teardown, ioCoordinator, host) = CreateWiredCoordinators(
                    createProgressBar: (title, cancellable) =>
                    {
                        createdBar = new FakeBulkProgressBar(title, cancellable);
                        return createdBar;
                    });

                using (runner)
                using (ioCoordinator)
                using (host)
                {
                    var coordinator = new ArchiveEditorBulkTransformCoordinator(
                        asyncOperationHost: host,
                        isIoRunning: () => ioCoordinator.IsRunning,
                        isDisposed: () => false,
                        isDisposing: () => false,
                        isClosing: () => teardown.IsClosing,
                        getCurrentArchive: () => archive,
                        beginTransactionScope: () =>
                        {
                            stepThreads.Add(("begin-tx", Environment.CurrentManagedThreadId));
                            return new ActionDisposable(() => stepThreads.Add(("end-tx", Environment.CurrentManagedThreadId)));
                        });

                    AsyncOperationOutcome<bool> outcome = await coordinator.ApplyScaleAsync(
                        promptScale: _ =>
                        {
                            stepThreads.Add(("prompt", Environment.CurrentManagedThreadId));
                            return new ApplyScaleRequest(new Vector3(2f, 2f, 2f), [AssetType.MovePoint], true, false);
                        },
                        captureSnapshot: (targetArchive, request) =>
                        {
                            stepThreads.Add(("capture", Environment.CurrentManagedThreadId));
                            return ArchiveModelTransformer.CaptureApplyScaleSnapshot(
                                targetArchive,
                                request.Scale,
                                request.AssetTypes,
                                host: HeadlessArchiveHost.Instance);
                        },
                        prepareScale: snapshot =>
                        {
                            stepThreads.Add(("prepare", Environment.CurrentManagedThreadId));
                            return ArchiveModelTransformer.PrepareApplyScale(snapshot);
                        },
                        applyPreparedScale: (targetArchive, prepared) =>
                        {
                            stepThreads.Add(("apply", Environment.CurrentManagedThreadId));
                            return ArchiveModelTransformer.ApplyPreparedScale(targetArchive, prepared, notifyPerHost: false);
                        },
                        commitAssetPropertyChanges: mutatedHosts => stepThreads.Add(($"commit:{mutatedHosts.Count}", Environment.CurrentManagedThreadId)),
                        recalculateAllMatrices: () => stepThreads.Add(("recalculate", Environment.CurrentManagedThreadId)));

                    Assert.True(outcome.Succeeded);
                    Assert.True(outcome.Result);
                    Assert.Equal(["prompt", "capture", "prepare", "begin-tx", "apply", "commit:1", "end-tx", "recalculate"], stepThreads.Select(s => s.Step).ToArray());

                    Assert.Equal(uiThreadId, stepThreads.Single(s => s.Step == "prompt").ThreadId);
                    Assert.Equal(uiThreadId, stepThreads.Single(s => s.Step == "capture").ThreadId);
                    Assert.NotEqual(uiThreadId, stepThreads.Single(s => s.Step == "prepare").ThreadId);
                    Assert.Equal(uiThreadId, stepThreads.Single(s => s.Step == "begin-tx").ThreadId);
                    Assert.Equal(uiThreadId, stepThreads.Single(s => s.Step == "apply").ThreadId);
                    Assert.Equal(uiThreadId, stepThreads.Single(s => s.Step == "commit:1").ThreadId);
                    Assert.Equal(uiThreadId, stepThreads.Single(s => s.Step == "end-tx").ThreadId);
                    Assert.Equal(uiThreadId, stepThreads.Single(s => s.Step == "recalculate").ThreadId);

                    Assert.NotNull(createdBar);
                    Assert.Equal("Apply Scale", createdBar.Title);
                    Assert.False(createdBar.Cancellable);
                    Assert.True(createdBar.Shown);
                    Assert.True(createdBar.Closed);
                    Assert.True(createdBar.Disposed);
                    Assert.Contains(createdBar.Reported, p => p.IsIndeterminate);
                }
            }
            finally
            {
                archive.Dispose();
            }
        });
    }

    [Fact]
    public async Task BulkTransformCoordinator_ConvertArchiveAndMergeSimilarAssets_RunTransformsOffUiThreadAndKeepCallbacksOnUiThread()
    {
        await RunOnSingleThreadSyncContextAsync(async uiThreadId =>
        {
            var archive = CreateHeadlessArchive();
            try
            {
                var createdBars = new List<FakeBulkProgressBar>();
                var (runner, teardown, ioCoordinator, host) = CreateWiredCoordinators(
                    createProgressBar: (title, cancellable) =>
                    {
                        var bar = new FakeBulkProgressBar(title, cancellable);
                        createdBars.Add(bar);
                        return bar;
                    });

                using (runner)
                using (ioCoordinator)
                using (host)
                {
                    var convertSteps = new List<(string Step, int ThreadId)>();
                    var coordinator = new ArchiveEditorBulkTransformCoordinator(
                        asyncOperationHost: host,
                        isIoRunning: () => ioCoordinator.IsRunning,
                        isDisposed: () => false,
                        isDisposing: () => false,
                        isClosing: () => teardown.IsClosing,
                        getCurrentArchive: () => archive,
                        beginTransactionScope: () =>
                        {
                            convertSteps.Add(("begin-tx", Environment.CurrentManagedThreadId));
                            return new ActionDisposable(() => convertSteps.Add(("end-tx", Environment.CurrentManagedThreadId)));
                        });

                    AsyncOperationOutcome<bool> convertOutcome = await coordinator.ConvertArchiveAsync(
                        promptArchiveHeader: _ =>
                        {
                            convertSteps.Add(("prompt", Environment.CurrentManagedThreadId));
                            return new ArchiveHeaderEditResult(Platform.PlayStation2, GameVersion.BFBB, DateTime.UnixEpoch, "TEST");
                        },
                        captureSnapshot: (_, header) =>
                        {
                            convertSteps.Add(("capture", Environment.CurrentManagedThreadId));
                            return header;
                        },
                        prepareConversion: header =>
                        {
                            convertSteps.Add(("prepare", Environment.CurrentManagedThreadId));
                            return (header, (IReadOnlyList<string>)["TEST_ASSET"]);
                        },
                        applyPreparedConversion: (_, prepared) =>
                        {
                            convertSteps.Add(("apply", Environment.CurrentManagedThreadId));
                            return prepared.Item2;
                        },
                        onConverted: (_, unconvertable) =>
                        {
                            Assert.Equal(["TEST_ASSET"], unconvertable.ToArray());
                            convertSteps.Add(("on-converted", Environment.CurrentManagedThreadId));
                        });

                    Assert.True(convertOutcome.Succeeded);
                    Assert.True(convertOutcome.Result);
                    Assert.Equal(["prompt", "capture", "prepare", "begin-tx", "apply", "end-tx", "on-converted"], convertSteps.Select(s => s.Step).ToArray());
                    Assert.Equal(uiThreadId, convertSteps.Single(s => s.Step == "prompt").ThreadId);
                    Assert.Equal(uiThreadId, convertSteps.Single(s => s.Step == "capture").ThreadId);
                    Assert.NotEqual(uiThreadId, convertSteps.Single(s => s.Step == "prepare").ThreadId);
                    Assert.Equal(uiThreadId, convertSteps.Single(s => s.Step == "begin-tx").ThreadId);
                    Assert.Equal(uiThreadId, convertSteps.Single(s => s.Step == "apply").ThreadId);
                    Assert.Equal(uiThreadId, convertSteps.Single(s => s.Step == "end-tx").ThreadId);
                    Assert.Equal(uiThreadId, convertSteps.Single(s => s.Step == "on-converted").ThreadId);

                    convertSteps.Clear();
                    AsyncOperationOutcome<bool> mergeOutcome = await coordinator.MergeSimilarAssetsAsync(
                        captureSnapshot: _ =>
                        {
                            convertSteps.Add(("capture", Environment.CurrentManagedThreadId));
                            return 1;
                        },
                        prepareMerge: s =>
                        {
                            convertSteps.Add(("prepare", Environment.CurrentManagedThreadId));
                            return s;
                        },
                        applyPreparedMerge: (_, _) => convertSteps.Add(("apply", Environment.CurrentManagedThreadId)));

                    Assert.True(mergeOutcome.Succeeded);
                    Assert.True(mergeOutcome.Result);
                    Assert.Equal(["capture", "prepare", "begin-tx", "apply", "end-tx"], convertSteps.Select(s => s.Step).ToArray());
                    Assert.Equal(uiThreadId, convertSteps.Single(s => s.Step == "capture").ThreadId);
                    Assert.NotEqual(uiThreadId, convertSteps.Single(s => s.Step == "prepare").ThreadId);
                    Assert.Equal(uiThreadId, convertSteps.Single(s => s.Step == "begin-tx").ThreadId);
                    Assert.Equal(uiThreadId, convertSteps.Single(s => s.Step == "apply").ThreadId);
                    Assert.Equal(uiThreadId, convertSteps.Single(s => s.Step == "end-tx").ThreadId);

                    Assert.Equal(2, createdBars.Count);
                    Assert.Equal("Convert Archive", createdBars[0].Title);
                    Assert.False(createdBars[0].Cancellable);
                    Assert.True(createdBars[0].Closed && createdBars[0].Disposed);
                    Assert.Equal("Merge Similar Assets", createdBars[1].Title);
                    Assert.False(createdBars[1].Cancellable);
                    Assert.True(createdBars[1].Closed && createdBars[1].Disposed);
                }
            }
            finally
            {
                archive.Dispose();
            }
        });
    }

    [Fact]
    public async Task BulkTransformCoordinator_SurfacesErrorsThroughCentralizedHandlerForAllBulkTransforms()
    {
        var archive = CreateHeadlessArchive();
        try
        {
            var reportedErrors = new List<(string Operation, string Message)>();
            var (runner, teardown, ioCoordinator, host) = CreateWiredCoordinators(
                onError: (operationName, ex) => reportedErrors.Add((operationName, ex.Message)));

            using (runner)
            using (ioCoordinator)
            using (host)
            {
                var coordinator = new ArchiveEditorBulkTransformCoordinator(
                    asyncOperationHost: host,
                    isIoRunning: () => ioCoordinator.IsRunning,
                    isDisposed: () => false,
                    isDisposing: () => false,
                    isClosing: () => teardown.IsClosing,
                    getCurrentArchive: () => archive,
                    beginTransactionScope: () => new ActionDisposable(() => { }));

                AsyncOperationOutcome<bool> scaleError = await coordinator.ApplyScaleAsync(
                    promptScale: _ => new ApplyScaleRequest(new Vector3(2f), [AssetType.MovePoint], true, false),
                    captureSnapshot: (_, _) => 0,
                    prepareScale: _ => (int)throwScale(),
                    applyPreparedScale: (_, _) => { Assert.Fail("Apply should not run after scale failure"); return []; },
                    commitAssetPropertyChanges: _ => Assert.Fail("Commit should not run after scale failure"));

                static int throwScale() => throw new InvalidOperationException("scale boom");

                Assert.True(scaleError.Executed);
                Assert.False(scaleError.Succeeded);
                Assert.Equal("scale boom", scaleError.Error?.Message);

                AsyncOperationOutcome<bool> convertError = await coordinator.ConvertArchiveAsync(
                    promptArchiveHeader: _ => new ArchiveHeaderEditResult(Platform.PlayStation2, GameVersion.BFBB, DateTime.UnixEpoch, "TEST"),
                    captureSnapshot: (_, _) => 0,
                    prepareConversion: _ => (int)throwConvert(),
                    applyPreparedConversion: (_, _) => { Assert.Fail("Apply should not run after convert failure"); return Array.Empty<string>(); },
                    onConverted: (_, _) => Assert.Fail("onConverted should not run after convert failure"));

                static int throwConvert() => throw new InvalidOperationException("convert boom");

                Assert.True(convertError.Executed);
                Assert.False(convertError.Succeeded);
                Assert.Equal("convert boom", convertError.Error?.Message);

                AsyncOperationOutcome<bool> mergeError = await coordinator.MergeSimilarAssetsAsync(
                    captureSnapshot: _ => 0,
                    prepareMerge: _ => (int)throwMerge(),
                    applyPreparedMerge: (_, _) => Assert.Fail("Apply should not run after merge failure"));

                static int throwMerge() => throw new InvalidOperationException("merge boom");

                Assert.True(mergeError.Executed);
                Assert.False(mergeError.Succeeded);
                Assert.Equal("merge boom", mergeError.Error?.Message);

                Assert.Equal(
                    [
                        ("Apply Scale", "scale boom"),
                        ("Convert Archive", "convert boom"),
                        ("Merge Similar Assets", "merge boom"),
                    ],
                    reportedErrors);
            }
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public async Task BulkTransformCoordinator_SuppressesErrorReportingWhenClosingOrHostDisposedMidRun()
    {
        var archive = CreateHeadlessArchive();
        try
        {
            // Case 1: Form begins closing mid-run before background transform throws.
            var reportedWhileClosing = new List<(string Operation, Exception Error)>();
            bool isClosing = false;
            var (runner1, _, ioCoordinator1, host1) = CreateWiredCoordinators(
                onError: (op, ex) => reportedWhileClosing.Add((op, ex)));

            using (runner1)
            using (ioCoordinator1)
            using (host1)
            {
                var coordinator1 = new ArchiveEditorBulkTransformCoordinator(
                    asyncOperationHost: host1,
                    isIoRunning: () => ioCoordinator1.IsRunning,
                    isDisposed: () => false,
                    isDisposing: () => false,
                    isClosing: () => isClosing,
                    getCurrentArchive: () => archive,
                    beginTransactionScope: () => new ActionDisposable(() => { }));

                AsyncOperationOutcome<bool> closingOutcome = await coordinator1.MergeSimilarAssetsAsync(
                    captureSnapshot: _ => 0,
                    prepareMerge: _ =>
                    {
                        isClosing = true;
                        return throwClosing();
                    },
                    applyPreparedMerge: (_, _) => Assert.Fail("Apply should not run after error"));

                static int throwClosing() => throw new InvalidOperationException("closing mid-run");

                Assert.True(closingOutcome.Executed);
                Assert.IsType<InvalidOperationException>(closingOutcome.Error);
                Assert.Empty(reportedWhileClosing);
            }

            // Case 2: Host is disposed mid-run before background transform throws.
            var reportedWhileDisposed = new List<(string Operation, Exception Error)>();
            var (runner2, teardown2, ioCoordinator2, host2) = CreateWiredCoordinators(
                onError: (op, ex) => reportedWhileDisposed.Add((op, ex)));

            using (runner2)
            using (ioCoordinator2)
            {
                var coordinator2 = new ArchiveEditorBulkTransformCoordinator(
                    asyncOperationHost: host2,
                    isIoRunning: () => ioCoordinator2.IsRunning,
                    isDisposed: () => false,
                    isDisposing: () => false,
                    isClosing: () => teardown2.IsClosing,
                    getCurrentArchive: () => archive,
                    beginTransactionScope: () => new ActionDisposable(() => { }));

                AsyncOperationOutcome<bool> disposedOutcome = await coordinator2.ConvertArchiveAsync(
                    promptArchiveHeader: _ => new ArchiveHeaderEditResult(Platform.PlayStation2, GameVersion.BFBB, DateTime.UnixEpoch, "TEST"),
                    captureSnapshot: (_, _) => 0,
                    prepareConversion: _ =>
                    {
                        host2.Dispose();
                        return throwHostDisposed();
                    },
                    applyPreparedConversion: (_, _) => { Assert.Fail("Apply should not run after error"); return Array.Empty<string>(); });

                static int throwHostDisposed() => throw new InvalidOperationException("host disposed mid-run");

                Assert.True(disposedOutcome.Executed);
                Assert.IsType<InvalidOperationException>(disposedOutcome.Error);
                Assert.Empty(reportedWhileDisposed);
            }
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public async Task BulkTransformCoordinator_ConvertArchiveAsync_CanceledPrompt_NeverShowsProgressOrOpensTransaction()
    {
        var archive = CreateHeadlessArchive();
        try
        {
            int progressBarsCreated = 0;
            int transactionsOpened = 0;
            int prepareCalls = 0;
            int applyCalls = 0;
            int onConvertedCalls = 0;

            var (runner, teardown, ioCoordinator, host) = CreateWiredCoordinators(
                createProgressBar: (title, cancellable) =>
                {
                    progressBarsCreated++;
                    return new FakeBulkProgressBar(title, cancellable);
                });

            using (runner)
            using (ioCoordinator)
            using (host)
            {
                var coordinator = new ArchiveEditorBulkTransformCoordinator(
                    asyncOperationHost: host,
                    isIoRunning: () => ioCoordinator.IsRunning,
                    isDisposed: () => false,
                    isDisposing: () => false,
                    isClosing: () => teardown.IsClosing,
                    getCurrentArchive: () => archive,
                    beginTransactionScope: () =>
                    {
                        transactionsOpened++;
                        return new ActionDisposable(() => { });
                    });

                AsyncOperationOutcome<bool> outcome = await coordinator.ConvertArchiveAsync(
                    promptArchiveHeader: _ => null,
                    captureSnapshot: (arch, header) => arch.Transformer.CaptureEditPackSnapshot(header),
                    prepareConversion: snap =>
                    {
                        prepareCalls++;
                        return ArchiveTransformer.PrepareEditPack(snap);
                    },
                    applyPreparedConversion: (arch, prepared) =>
                    {
                        applyCalls++;
                        return arch.Transformer.ApplyPreparedEditPack(prepared);
                    },
                    onConverted: (_, _) => onConvertedCalls++);

                Assert.True(outcome.Succeeded);
                Assert.False(outcome.Result);
                Assert.Equal(0, progressBarsCreated);
                Assert.Equal(0, transactionsOpened);
                Assert.Equal(0, prepareCalls);
                Assert.Equal(0, applyCalls);
                Assert.Equal(0, onConvertedCalls);
                Assert.Equal(Platform.GameCube, archive.Platform);
                Assert.Equal(GameVersion.BFBB, archive.Game);
            }
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public async Task BulkTransformCoordinator_ConvertArchiveAsync_EndToEnd_PromptsBeforeProgressAndCommitsOnUiThread()
    {
        await RunOnSingleThreadSyncContextAsync(async uiThreadId =>
        {
            var archive = CreateHeadlessArchive();
            try
            {
                var sndi = new EvilSoundInfoAsset { Id = new EvilAssetId(0x63000001u), Name = "SNDI_UNCONV" };
                archive.AddNewAssetHost(AssetHost.FromEvilHop(sndi, GameVersion.BFBB, Platform.GameCube), 0);

                var headerSetThreads = new List<int>();
                archive.Subscriber.SubscribeToArchiveHeaderSet((_, _, _, _) =>
                    headerSetThreads.Add(Environment.CurrentManagedThreadId));

                FakeBulkProgressBar createdBar = null;
                bool progressBarExistedDuringPrompt = false;
                Platform platformDuringPrepare = default;
                int prepareThreadId = -1;
                int txBeginThreadId = -1;
                int txEndThreadId = -1;
                IReadOnlyList<string> reportedUnconvertable = null;

                var (runner, teardown, ioCoordinator, host) = CreateWiredCoordinators(
                    createProgressBar: (title, cancellable) =>
                    {
                        createdBar = new FakeBulkProgressBar(title, cancellable);
                        return createdBar;
                    });

                using (runner)
                using (ioCoordinator)
                using (host)
                {
                    var coordinator = new ArchiveEditorBulkTransformCoordinator(
                        asyncOperationHost: host,
                        isIoRunning: () => ioCoordinator.IsRunning,
                        isDisposed: () => false,
                        isDisposing: () => false,
                        isClosing: () => teardown.IsClosing,
                        getCurrentArchive: () => archive,
                        beginTransactionScope: () =>
                        {
                            txBeginThreadId = Environment.CurrentManagedThreadId;
                            return new ActionDisposable(() => txEndThreadId = Environment.CurrentManagedThreadId);
                        });

                    AsyncOperationOutcome<bool> outcome = await coordinator.ConvertArchiveAsync(
                        promptArchiveHeader: _ =>
                        {
                            progressBarExistedDuringPrompt = createdBar != null;
                            return new ArchiveHeaderEditResult(Platform.PlayStation2, GameVersion.Incredibles, DateTime.UnixEpoch, "CONVERTED");
                        },
                        captureSnapshot: (arch, header) => arch.Transformer.CaptureEditPackSnapshot(header),
                        prepareConversion: snap =>
                        {
                            prepareThreadId = Environment.CurrentManagedThreadId;
                            platformDuringPrepare = archive.Platform;
                            return ArchiveTransformer.PrepareEditPack(snap);
                        },
                        applyPreparedConversion: (arch, prepared) => arch.Transformer.ApplyPreparedEditPack(prepared),
                        onConverted: (_, unconvertable) => reportedUnconvertable = unconvertable);

                    Assert.True(outcome.Succeeded);
                    Assert.True(outcome.Result);
                    Assert.False(progressBarExistedDuringPrompt);
                    Assert.NotEqual(uiThreadId, prepareThreadId);
                    Assert.Equal(Platform.GameCube, platformDuringPrepare);
                    Assert.Equal(uiThreadId, txBeginThreadId);
                    Assert.Equal(uiThreadId, txEndThreadId);
                    Assert.Single(headerSetThreads);
                    Assert.Equal(uiThreadId, headerSetThreads[0]);
                    Assert.Equal(Platform.PlayStation2, archive.Platform);
                    Assert.Equal(GameVersion.Incredibles, archive.Game);
                    Assert.NotNull(reportedUnconvertable);
                    Assert.Contains(reportedUnconvertable, s => s.Contains("SNDI_UNCONV"));
                }
            }
            finally
            {
                archive.Dispose();
            }
        });
    }

    [Fact]
    public async Task BulkTransformCoordinator_MergeSimilarAssetsAsync_EndToEnd_PreparesOffThreadAndCommitsOnUiThread()
    {
        await RunOnSingleThreadSyncContextAsync(async uiThreadId =>
        {
            var archive = CreateHeadlessArchive();
            try
            {
                var coll1 = new EvilCollisionTableAsset { Id = new EvilAssetId(0x64000001u), Name = "COLL_1" };
                coll1.Entries.Add(new EvilCollisionTableAsset.Entry { ModelId = new EvilAssetId(0x11111111u), CollisionModelId = new EvilAssetId(0x22222222u) });
                var coll2 = new EvilCollisionTableAsset { Id = new EvilAssetId(0x64000002u), Name = "COLL_2" };
                coll2.Entries.Add(new EvilCollisionTableAsset.Entry { ModelId = new EvilAssetId(0x33333333u), CollisionModelId = new EvilAssetId(0x44444444u) });

                AssetHost host1 = archive.AddNewAssetHost(AssetHost.FromEvilHop(coll1, GameVersion.BFBB, Platform.GameCube), 0);
                AssetHost host2 = archive.AddNewAssetHost(AssetHost.FromEvilHop(coll2, GameVersion.BFBB, Platform.GameCube), 0);

                var hostRemovedThreads = new List<int>();
                var hostChangedThreads = new List<int>();
                archive.Subscriber.SubscribeToHostRemoved((_, _) => hostRemovedThreads.Add(Environment.CurrentManagedThreadId));
                host1.AssetPropertyChanged += _ => hostChangedThreads.Add(Environment.CurrentManagedThreadId);

                int prepareThreadId = -1;
                bool duplicatePresentDuringPrepare = false;
                int txBeginThreadId = -1;

                var (runner, teardown, ioCoordinator, host) = CreateWiredCoordinators();
                using (runner)
                using (ioCoordinator)
                using (host)
                {
                    var coordinator = new ArchiveEditorBulkTransformCoordinator(
                        asyncOperationHost: host,
                        isIoRunning: () => ioCoordinator.IsRunning,
                        isDisposed: () => false,
                        isDisposing: () => false,
                        isClosing: () => teardown.IsClosing,
                        getCurrentArchive: () => archive,
                        beginTransactionScope: () =>
                        {
                            txBeginThreadId = Environment.CurrentManagedThreadId;
                            return new ActionDisposable(() => { });
                        });

                    AsyncOperationOutcome<bool> outcome = await coordinator.MergeSimilarAssetsAsync(
                        captureSnapshot: arch => arch.TableManager.CaptureMergeTableAssetsSnapshot(),
                        prepareMerge: snap =>
                        {
                            prepareThreadId = Environment.CurrentManagedThreadId;
                            duplicatePresentDuringPrepare = archive.ContainsAsset(host2.AssetID);
                            return TableAssetManager.PrepareMergeTableAssets(snap);
                        },
                        applyPreparedMerge: (arch, prepared) => arch.TableManager.ApplyPreparedMergeTableAssets(prepared));

                    Assert.True(outcome.Succeeded);
                    Assert.True(outcome.Result);
                    Assert.NotEqual(uiThreadId, prepareThreadId);
                    Assert.True(duplicatePresentDuringPrepare);
                    Assert.Equal(uiThreadId, txBeginThreadId);

                    Assert.Single(hostRemovedThreads);
                    Assert.Equal(uiThreadId, hostRemovedThreads[0]);
                    Assert.Single(hostChangedThreads);
                    Assert.Equal(uiThreadId, hostChangedThreads[0]);

                    Assert.True(archive.ContainsAsset(host1.AssetID));
                    Assert.False(archive.ContainsAsset(host2.AssetID));
                    Assert.Equal(2, coll1.Entries.Count);
                }
            }
            finally
            {
                archive.Dispose();
            }
        });
    }

    [Fact]
    public async Task BulkTransformCoordinator_ApplyScaleAsync_EndToEndWithModelBake_PreparesOffThreadAndCommitsOnUiThread()
    {
        await RunOnSingleThreadSyncContextAsync(async uiThreadId =>
        {
            var archive = CreateHeadlessArchive();
            try
            {
                var minf = new EvilModelInfoAsset { Id = new EvilAssetId(0x65000001u), Name = "MINF_BAKE" };
                archive.AddNewAssetHost(AssetHost.FromEvilHop(minf, GameVersion.BFBB, Platform.GameCube), 0);

                var simp = new EvilSimpleObjectAsset
                {
                    Id = new EvilAssetId(0x65000002u),
                    Name = "SIMP_BAKE",
                    Position = new NumVector3(1f, 2f, 3f)
                };
                simp.Physical.ModelId = new EvilAssetId(minf.Id.Value);
                archive.AddNewAssetHost(AssetHost.FromEvilHop(simp, GameVersion.BFBB, Platform.GameCube), 0);

                var workspaceHost = new SingleArchiveWorkspaceHost(archive);
                var hostAddedThreads = new List<int>();
                archive.Subscriber.SubscribeToHostAdded(_ => hostAddedThreads.Add(Environment.CurrentManagedThreadId));

                int prepareThreadId = -1;
                int hostCountDuringPrepare = -1;
                NumVector3 positionDuringPrepare = default;
                int txBeginThreadId = -1;
                int commitThreadId = -1;

                var (runner, teardown, ioCoordinator, opHost) = CreateWiredCoordinators();
                using (runner)
                using (ioCoordinator)
                using (opHost)
                {
                    var coordinator = new ArchiveEditorBulkTransformCoordinator(
                        asyncOperationHost: opHost,
                        isIoRunning: () => ioCoordinator.IsRunning,
                        isDisposed: () => false,
                        isDisposing: () => false,
                        isClosing: () => teardown.IsClosing,
                        getCurrentArchive: () => archive,
                        beginTransactionScope: () =>
                        {
                            txBeginThreadId = Environment.CurrentManagedThreadId;
                            return new ActionDisposable(() => { });
                        });

                    AsyncOperationOutcome<bool> outcome = await coordinator.ApplyScaleAsync(
                        promptScale: _ => new ApplyScaleRequest(
                            new Vector3(2f, 3f, 4f),
                            [AssetType.SimpleObject],
                            BakeEntityUnproportionalScales: true,
                            BakeNpcVilScales: false),
                        captureSnapshot: (arch, req) => ArchiveModelTransformer.CaptureApplyScaleSnapshot(
                            arch,
                            req.Scale,
                            req.AssetTypes,
                            req.BakeEntityUnproportionalScales,
                            req.BakeNpcVilScales,
                            host: workspaceHost),
                        prepareScale: snap =>
                        {
                            prepareThreadId = Environment.CurrentManagedThreadId;
                            hostCountDuringPrepare = archive.Hosts.Count();
                            positionDuringPrepare = simp.Position;
                            return ArchiveModelTransformer.PrepareApplyScale(snap);
                        },
                        applyPreparedScale: (arch, prepared) => ArchiveModelTransformer.ApplyPreparedScale(arch, prepared, notifyPerHost: false),
                        commitAssetPropertyChanges: _ => commitThreadId = Environment.CurrentManagedThreadId);

                    Assert.True(outcome.Succeeded);
                    Assert.True(outcome.Result);
                    Assert.NotEqual(uiThreadId, prepareThreadId);
                    Assert.Equal(2, hostCountDuringPrepare);
                    Assert.Equal(new NumVector3(1f, 2f, 3f), positionDuringPrepare);
                    Assert.Equal(uiThreadId, txBeginThreadId);
                    Assert.Equal(uiThreadId, commitThreadId);

                    Assert.Single(hostAddedThreads);
                    Assert.Equal(uiThreadId, hostAddedThreads[0]);
                    Assert.Equal(3, archive.Hosts.Count());
                    Assert.Equal(new NumVector3(2f, 6f, 12f), simp.Position);
                    Assert.NotEqual(minf.Id.Value, simp.Physical.ModelId.Value);
                    Assert.True(archive.ContainsAsset(simp.Physical.ModelId.Value));
                }
            }
            finally
            {
                archive.Dispose();
            }
        });
    }

    [Fact]
    public async Task BulkTransformCoordinator_ArchiveSwappedDuringBackgroundPrepare_SkipsTransactionAndCommit()
    {
        var archiveA = CreateHeadlessArchive();
        var archiveB = CreateHeadlessArchive();
        try
        {
            var (runner, teardown, ioCoordinator, host) = CreateWiredCoordinators();
            using (runner)
            using (ioCoordinator)
            using (host)
            {
                Archive currentArchive = archiveA;
                int transactions = 0;
                int applies = 0;

                var coordinator = new ArchiveEditorBulkTransformCoordinator(
                    asyncOperationHost: host,
                    isIoRunning: () => ioCoordinator.IsRunning,
                    isDisposed: () => false,
                    isDisposing: () => false,
                    isClosing: () => teardown.IsClosing,
                    getCurrentArchive: () => currentArchive,
                    beginTransactionScope: () =>
                    {
                        transactions++;
                        return new ActionDisposable(() => { });
                    });

                AsyncOperationOutcome<bool> scaleOutcome = await coordinator.ApplyScaleAsync(
                    promptScale: _ => new ApplyScaleRequest(new Vector3(2f), [AssetType.MovePoint], true, false),
                    captureSnapshot: (_, _) => 0,
                    prepareScale: s => { currentArchive = archiveB; return s; },
                    applyPreparedScale: (_, _) => { applies++; return []; },
                    commitAssetPropertyChanges: _ => applies++);

                currentArchive = archiveA;
                AsyncOperationOutcome<bool> convertOutcome = await coordinator.ConvertArchiveAsync(
                    promptArchiveHeader: _ => new ArchiveHeaderEditResult(Platform.PlayStation2, GameVersion.BFBB, DateTime.UnixEpoch, "TEST"),
                    captureSnapshot: (_, _) => 0,
                    prepareConversion: s => { currentArchive = archiveB; return s; },
                    applyPreparedConversion: (_, _) => { applies++; return Array.Empty<string>(); },
                    onConverted: (_, _) => applies++);

                currentArchive = archiveA;
                AsyncOperationOutcome<bool> mergeOutcome = await coordinator.MergeSimilarAssetsAsync(
                    captureSnapshot: _ => 0,
                    prepareMerge: s => { currentArchive = archiveB; return s; },
                    applyPreparedMerge: (_, _) => applies++);

                Assert.True(scaleOutcome.Succeeded);
                Assert.False(scaleOutcome.Result);
                Assert.True(convertOutcome.Succeeded);
                Assert.False(convertOutcome.Result);
                Assert.True(mergeOutcome.Succeeded);
                Assert.False(mergeOutcome.Result);
                Assert.Equal(0, transactions);
                Assert.Equal(0, applies);
            }
        }
        finally
        {
            archiveA.Dispose();
            archiveB.Dispose();
        }
    }

    private sealed class SingleArchiveWorkspaceHost(Archive archive) : IArchiveHost
    {
        public IArchivePromptService Prompts => HeadlessArchiveHost.Instance.Prompts;
        public IArchiveWorkspaceHost Workspace { get; } = new WorkspaceImpl(archive);
        public IArchiveDisplaySink Display => HeadlessArchiveHost.Instance.Display;
        public IRaycastProvider Raycast => HeadlessArchiveHost.Instance.Raycast;
        public IUndoTransactionHost Undo => HeadlessArchiveHost.Instance.Undo;
        public IResourcePathProvider Resources => HeadlessArchiveHost.Instance.Resources;

        private sealed class WorkspaceImpl(Archive archive) : IArchiveWorkspaceHost
        {
            public IEnumerable<Archive> OpenArchives => [archive];
            public Archive FindArchiveContainingAsset(uint assetID) => archive.ContainsAsset(assetID) ? archive : null;
            public Archive FindArchiveContainingAsset(Asset asset) => asset != null && archive.ContainsAsset(asset.assetID) ? archive : null;
            public void CloseAssetEditor(Asset asset) { }
            public void CloseAssetEditor(AssetHost host) { }
            public void RegisterArchiveSubscriptions(Archive a) { }
        }
    }

    private static Task RunOnSingleThreadSyncContextAsync(Func<int, Task> body)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            using var syncContext = new SingleThreadSynchronizationContext();
            SynchronizationContext.SetSynchronizationContext(syncContext);
            int uiThreadId = Environment.CurrentManagedThreadId;

            Task task;
            try
            {
                task = body(uiThreadId);
            }
            catch (Exception ex)
            {
                completion.TrySetException(ex);
                return;
            }

            task.ContinueWith(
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
                TaskScheduler.Default);

            syncContext.RunMessageLoop();
        })
        {
            IsBackground = true,
            Name = "BulkTransformTestUiThread"
        };

        thread.Start();
        return completion.Task.WaitAsync(TimeSpan.FromSeconds(30));
    }

    private sealed class SingleThreadSynchronizationContext : SynchronizationContext, IDisposable
    {
        private readonly System.Collections.Concurrent.BlockingCollection<(SendOrPostCallback Callback, object State)> queue = new();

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

        public void Complete() => queue.CompleteAdding();

        public void RunMessageLoop()
        {
            foreach (var (callback, state) in queue.GetConsumingEnumerable())
                callback(state);
        }

        public void Dispose() => queue.Dispose();
    }

    private sealed class FakeBulkProgressBar(string title, bool cancellable) : IAsyncProgressBar
    {
        private readonly List<OperationProgress> reported = [];

        public string Title { get; } = title;
        public bool Cancellable { get; } = cancellable;
        public bool Shown { get; private set; }
        public bool Closed { get; private set; }
        public bool Disposed { get; private set; }
        public IReadOnlyList<OperationProgress> Reported => reported;

        public event EventHandler CancelRequested
        {
            add { }
            remove { }
        }

        public IProgress<OperationProgress> CreateProgress() => new InlineProgress(reported);
        public void SetProgressBar(int min, int max, int step) { }
        public void PerformStep(string label = "") { }
        public void ReportProgress(OperationProgress progress)
        {
            if (progress != null)
                reported.Add(progress);
        }
        public void Show() => Shown = true;
        public void Close() => Closed = true;
        public void Dispose() => Disposed = true;

        private sealed class InlineProgress(List<OperationProgress> target) : IProgress<OperationProgress>
        {
            public void Report(OperationProgress value)
            {
                if (value != null)
                    target.Add(value);
            }
        }
    }

    private static void RunOnSta(Action action)
    {
        Exception failure = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception exception) { failure = exception; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "Bulk transform STA test did not complete.");
        if (failure != null)
            ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private sealed class ActionDisposable(Action onDispose) : IDisposable
    {
        public void Dispose() => onDispose();
    }

    private sealed class DisposableEnumerable(object[] items) : IEnumerable, IDisposable
    {
        private bool disposed;

        public IEnumerator GetEnumerator()
        {
            if (disposed)
                throw new ObjectDisposedException(nameof(DisposableEnumerable));

            foreach (object item in items)
            {
                if (disposed)
                    throw new ObjectDisposedException(nameof(DisposableEnumerable));
                yield return item;
            }
        }

        public void Dispose() => disposed = true;
    }

    private sealed class SingleEnumerationAssetTypes(AssetType[] types) : IEnumerable<AssetType>
    {
        public int EnumerationCount { get; private set; }

        public IEnumerator<AssetType> GetEnumerator()
        {
            EnumerationCount++;
            if (EnumerationCount > 1)
                throw new InvalidOperationException("assetTypes sequence was enumerated more than once.");

            foreach (AssetType type in types)
                yield return type;
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
