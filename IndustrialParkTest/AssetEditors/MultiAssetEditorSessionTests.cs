using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Gizmos;
using IndustrialPark.Undo;
using SharpDX;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using Xunit;
using IndustrialPark.Undo.Actions;
using IndustrialPark.AssetEditors;
using IndustrialPark.ArchiveEditors.Other;
using LegacyAsset = IndustrialPark.Assets.Asset;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialParkTest.AssetEditors;

public sealed class MultiAssetEditorSessionTests
{
    private static Archive CreateArchive(
        GameVersion game = GameVersion.Incredibles,
        Platform platform = Platform.GameCube) =>
        new(
            platform,
            game,
            new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            "2026-01-01",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: HeadlessArchiveHost.Instance);

    private static AssetHost CreateEvilHopSlideHost(uint assetId, string name, bool isEnabled = true)
    {
        var slide = (SlidePropertyAsset)EvilHopCodecParityFixtures.CreateAsset(
            AssetType.SlideProperty,
            GameVersion.Incredibles,
            Platform.GameCube);
        slide.Id = new AssetId(assetId);
        slide.Name = name;
        slide.IsEnabled = isEnabled;
        return AssetHost.FromEvilHop(slide, GameVersion.Incredibles, Platform.GameCube);
    }

    private static AssetHost CreateLegacyTrigHost(uint assetId, string name)
    {
        var trig = new DynaEnemyIN2Rat(name, Vector3.Zero);
        trig.assetID = assetId;
        return AssetHost.FromLegacy(trig, Platform.GameCube, trig.alignment);
    }

    private sealed class CountingUndoAction(Action onUndo = null, Action onRedo = null) : IReversibleAction
    {
        public int UndoCount { get; private set; }
        public int RedoCount { get; private set; }

        public void Undo()
        {
            UndoCount++;
            onUndo?.Invoke();
        }

        public void Redo()
        {
            RedoCount++;
            onRedo?.Invoke();
        }

        public override string ToString() => nameof(CountingUndoAction);
    }

    [Fact]
    public void TryRebind_RespectsArchiveOwnership_AndPreventsCrossArchiveCollision()
    {
        var archiveA = CreateArchive();
        var archiveB = CreateArchive();

        const uint sharedId = 0x11223344u;
        var hostA1 = CreateEvilHopSlideHost(sharedId, "ARCHIVE_A_SLIDE_1", isEnabled: true);
        var hostA2 = CreateEvilHopSlideHost(0x11223345u, "ARCHIVE_A_SLIDE_2", isEnabled: true);
        var hostBReplacement = CreateEvilHopSlideHost(sharedId, "ARCHIVE_B_SLIDE_NEW", isEnabled: false);
        var hostAReplacement = CreateEvilHopSlideHost(sharedId, "ARCHIVE_A_SLIDE_NEW", isEnabled: false);

        int refreshCount = 0;
        var session = new MultiAssetEditorSession(
            [hostA1, hostA2],
            archiveA,
            () => refreshCount++);

        // Rebind from Archive B with identical AssetID and AssetType must NOT touch Archive A's slot.
        Assert.False(session.TryRebind(archiveB, hostBReplacement));
        Assert.Same(hostA1, session.AssetHosts[0]);
        Assert.Same(hostA2, session.AssetHosts[1]);

        // Rebind from null archive also must NOT touch Archive A's slot.
        Assert.False(session.TryRebind(null, hostBReplacement));
        Assert.Same(hostA1, session.AssetHosts[0]);

        // Rebind from Archive A replaces slot 0 and swaps subscriptions.
        Assert.True(session.TryRebind(archiveA, hostAReplacement));
        Assert.Same(hostAReplacement, session.AssetHosts[0]);
        Assert.Same(hostA2, session.AssetHosts[1]);
        Assert.Same(archiveA, session.GetOwnerArchive(0));
        Assert.Same(archiveA, session.GetOwnerArchive(1));

        // Old host notifications are ignored; new host notifications trigger refresh.
        hostA1.NotifyAssetChanged(true);
        Assert.Equal(0, refreshCount);

        hostAReplacement.NotifyAssetChanged(true);
        Assert.Equal(1, refreshCount);

        session.DetachAll();
    }

    [Fact]
    public void TryRebind_MixedArchiveSession_RebindsOnlySlotMatchingTargetArchive()
    {
        var archiveA = CreateArchive();
        var archiveB = CreateArchive();

        const uint sharedId = 0x22334455u;
        var hostA = CreateEvilHopSlideHost(sharedId, "A_ORIGINAL");
        var hostB = CreateEvilHopSlideHost(sharedId, "B_ORIGINAL");
        var hostBNew = CreateEvilHopSlideHost(sharedId, "B_REBOUND");

        var session = new MultiAssetEditorSession(
            [hostA, hostB],
            [archiveA, archiveB]);

        Assert.True(session.TryRebind(archiveB, hostBNew));
        Assert.Same(hostA, session.AssetHosts[0]);
        Assert.Same(hostBNew, session.AssetHosts[1]);
        Assert.Same(archiveA, session.GetOwnerArchive(0));
        Assert.Same(archiveB, session.GetOwnerArchive(1));

        session.DetachAll();
    }

    [Fact]
    public void ReplaceMatchingHosts_ArchiveScopedOverload_ChecksArchiveIdAndType()
    {
        var archiveA = CreateArchive();
        var archiveB = CreateArchive();

        var host1 = CreateEvilHopSlideHost(0x33445501u, "SLIDE_1");
        var host2 = CreateEvilHopSlideHost(0x33445502u, "SLIDE_2");
        var hosts = new[] { host1, host2 };
        var archives = new[] { archiveA, archiveB };

        var replacementWrongArchive = CreateEvilHopSlideHost(0x33445501u, "SLIDE_1_B");
        var replacementWrongType = AssetHost.FromEvilHop(
            new MarkerAsset { Id = new AssetId(0x33445501u), Name = "MARKER_1" },
            GameVersion.Incredibles,
            Platform.GameCube);
        var replacementMatch = CreateEvilHopSlideHost(0x33445501u, "SLIDE_1_A_NEW");

        Assert.False(InternalMultiAssetEditor.ReplaceMatchingHosts(hosts, archives, archiveB, replacementWrongArchive));
        Assert.False(InternalMultiAssetEditor.ReplaceMatchingHosts(hosts, archives, archiveA, replacementWrongType));
        Assert.Same(host1, hosts[0]);

        Assert.True(InternalMultiAssetEditor.ReplaceMatchingHosts(hosts, archives, archiveA, replacementMatch));
        Assert.Same(replacementMatch, hosts[0]);
        Assert.Same(host2, hosts[1]);
    }

    [Fact]
    public void ResolveOwnerArchives_UsesExplicitArchiveOrFallsBackToPerHostResolver()
    {
        var archiveA = CreateArchive();
        var archiveB = CreateArchive();
        var host1 = CreateEvilHopSlideHost(0x44556601u, "H1");
        var host2 = CreateEvilHopSlideHost(0x44556602u, "H2");

        var explicitResolved = MultiAssetEditorSession.ResolveOwnerArchives(
            [host1, host2],
            archiveA,
            _ => archiveB);
        Assert.Equal([archiveA, archiveA], explicitResolved);

        var perHostResolved = MultiAssetEditorSession.ResolveOwnerArchives(
            [host1, host2],
            explicitArchive: null,
            h => ReferenceEquals(h, host1) ? archiveA : archiveB);
        Assert.Equal([archiveA, archiveB], perHostResolved);
    }

    [Fact]
    public void ContainsAssetAndContainsHost_MatchByReferenceNotBareAssetId()
    {
        var archiveA = CreateArchive();
        const uint collidingId = 0x55667788u;

        var legacyHostA = CreateLegacyTrigHost(collidingId, "TRIG_A");
        var legacyHostB = CreateLegacyTrigHost(collidingId, "TRIG_B");
        var legacyHostASameAssetWrapper = AssetHost.FromLegacy(
            legacyHostA.LegacyAsset,
            Platform.GameCube,
            legacyHostA.LegacyAsset.alignment);

        var evilHostA = CreateEvilHopSlideHost(0x55667789u, "SLIDE_A");
        var evilHostB = CreateEvilHopSlideHost(0x55667789u, "SLIDE_B");
        var evilHostASameAssetWrapper = AssetHost.FromEvilHop(
            evilHostA.EvilHopAsset,
            GameVersion.Incredibles,
            Platform.GameCube);

        var session = new MultiAssetEditorSession([legacyHostA, evilHostA], archiveA);

        // Exact LegacyAsset matches; colliding-ID asset from another archive does not.
        Assert.True(session.ContainsAsset(legacyHostA.LegacyAsset));
        Assert.False(session.ContainsAsset(legacyHostB.LegacyAsset));
        Assert.False(session.ContainsAsset(null));

        // Exact AssetHost, same LegacyAsset wrapper, and same EvilHopAsset wrapper all match.
        Assert.True(session.ContainsHost(legacyHostA));
        Assert.True(session.ContainsHost(legacyHostASameAssetWrapper));
        Assert.True(session.ContainsHost(evilHostA));
        Assert.True(session.ContainsHost(evilHostASameAssetWrapper));

        // Distinct instances with colliding IDs do NOT match.
        Assert.False(session.ContainsHost(legacyHostB));
        Assert.False(session.ContainsHost(evilHostB));
        Assert.False(session.ContainsHost(null));

        session.DetachAll();
    }

    [Fact]
    public void SubscriptionLifecycle_AttachesRebindsAndDetaches_ForLegacyAndEvilHopHosts()
    {
        var archive = CreateArchive();
        var legacyHostOld = CreateLegacyTrigHost(0x66778801u, "LEGACY_OLD");
        var legacyHostNew = CreateLegacyTrigHost(0x66778801u, "LEGACY_NEW");
        var evilHostOld = CreateEvilHopSlideHost(0x66778802u, "EVIL_OLD");
        var evilHostNew = CreateEvilHopSlideHost(0x66778802u, "EVIL_NEW");

        int refreshCount = 0;
        var session = new MultiAssetEditorSession(
            [legacyHostOld, evilHostOld],
            archive,
            () => refreshCount++);

        Assert.True(session.IsSubscribed);

        // External changes on both legacy and EvilHop hosts fire refresh callback.
        legacyHostOld.LegacyAsset.InvokePropertyChanged(true);
        Assert.Equal(1, refreshCount);

        evilHostOld.NotifyAssetChanged(true);
        Assert.Equal(2, refreshCount);

        // Rebind legacy host -> old stops firing, new fires.
        Assert.True(session.TryRebind(archive, legacyHostNew));
        legacyHostOld.LegacyAsset.InvokePropertyChanged(true);
        Assert.Equal(2, refreshCount);

        legacyHostNew.LegacyAsset.InvokePropertyChanged(false);
        Assert.Equal(3, refreshCount);

        // Rebind EvilHop host -> old stops firing, new fires.
        Assert.True(session.TryRebind(archive, evilHostNew));
        evilHostOld.NotifyAssetChanged(true);
        Assert.Equal(3, refreshCount);

        evilHostNew.NotifyAssetChanged(false);
        Assert.Equal(4, refreshCount);

        // DetachAll unsubscribes every host and is idempotent.
        session.DetachAll();
        session.DetachAll();
        Assert.False(session.IsSubscribed);

        legacyHostNew.LegacyAsset.InvokePropertyChanged(true);
        evilHostNew.NotifyAssetChanged(true);
        Assert.Equal(4, refreshCount);

        // Rebind after DetachAll does not leak new subscriptions.
        var evilHostAfterClose = CreateEvilHopSlideHost(0x66778802u, "EVIL_AFTER_CLOSE");
        Assert.True(session.TryRebind(archive, evilHostAfterClose));
        evilHostAfterClose.NotifyAssetChanged(true);
        Assert.Equal(4, refreshCount);
    }

    [Fact]
    public void SuppressNotifications_SuppressesSelfRefreshDuringNotifyAssetsChanged_WhilePreservingExternalListeners()
    {
        var archive = CreateArchive();
        var legacyHost = CreateLegacyTrigHost(0x77889901u, "BATCH_LEGACY");
        var evilHost = CreateEvilHopSlideHost(0x77889902u, "BATCH_EVIL");

        int sessionRefreshCount = 0;
        int externalLegacyCount = 0;
        int externalEvilCount = 0;
        int explicitGridRefreshCount = 0;

        legacyHost.LegacyAsset.PropertyChanged += _ => externalLegacyCount++;
        evilHost.AssetPropertyChanged += _ => externalEvilCount++;

        var session = new MultiAssetEditorSession(
            [legacyHost, evilHost],
            archive,
            () => sessionRefreshCount++);

        var fakeScopeOwner = new object();
        var notifier = InternalMultiAssetEditor.CreatePropertyChangeNotifier(
            session.AssetHosts,
            _ => fakeScopeOwner,
            _ => new TransactionScope(() => { }, () => { }),
            invalidatePlacementCache: null,
            refreshGrid: () => explicitGridRefreshCount++,
            suppressSelfRefresh: session.SuppressNotifications);

        notifier.NotifyPropertyChanged();

        // External listeners saw both notifications, explicit grid refresh ran once, and 0 redundant self-refreshes fired.
        Assert.Equal(1, externalLegacyCount);
        Assert.Equal(1, externalEvilCount);
        Assert.Equal(1, explicitGridRefreshCount);
        Assert.Equal(0, sessionRefreshCount);
        Assert.False(session.IsSuppressingNotifications);

        // Nested suppression + double-dispose safety + exception recovery.
        Assert.Throws<InvalidOperationException>((Action)(() =>
        {
            using var outer = session.SuppressNotifications();
            using var inner = session.SuppressNotifications();
            Assert.True(session.IsSuppressingNotifications);
            legacyHost.LegacyAsset.InvokePropertyChanged(false);
            inner.Dispose();
            inner.Dispose(); // double-dispose must not decrement outer scope
            Assert.True(session.IsSuppressingNotifications);
            evilHost.NotifyAssetChanged(false);
            throw new InvalidOperationException("boom");
        }));

        Assert.False(session.IsSuppressingNotifications);
        Assert.Equal(0, sessionRefreshCount);

        // External notifications after suppression resumes refresh normally.
        legacyHost.LegacyAsset.InvokePropertyChanged(true);
        evilHost.NotifyAssetChanged(true);
        Assert.Equal(2, sessionRefreshCount);

        session.DetachAll();
    }

    [Fact]
    public void TryDispatchUndoRedoKeyDown_DispatchesShortcutsWhenNotEditingText_AndSkipsWhenTextInputFocused()
    {
        var action = new CountingUndoAction();
        var undoBuffer = new UndoBuffer();
        undoBuffer.AddAction(new MultiAction(null, [action]));

        // Text input focused -> all shortcuts skipped.
        var textUndoArgs = new KeyEventArgs(Keys.Control | Keys.Z);
        Assert.False(AssetEditorShortcutRouter.TryDispatchUndoRedoKeyDown(textUndoArgs, isTextInputFocused: true, undoBuffer));
        Assert.False(textUndoArgs.Handled);
        Assert.False(textUndoArgs.SuppressKeyPress);
        Assert.Equal(0, action.UndoCount);

        var textRedoArgs = new KeyEventArgs(Keys.Control | Keys.Y);
        Assert.False(AssetEditorShortcutRouter.TryDispatchUndoRedoKeyDown(textRedoArgs, isTextInputFocused: true, undoBuffer));
        Assert.False(textRedoArgs.Handled);
        Assert.Equal(0, action.RedoCount);

        // Ctrl+Z -> Undo (also works via HandleEditorKeyDown when editor is null).
        var undoArgs = new KeyEventArgs(Keys.Control | Keys.Z);
        AssetEditorShortcutRouter.HandleEditorKeyDown(null, undoArgs, undoBuffer);
        Assert.True(undoArgs.Handled);
        Assert.True(undoArgs.SuppressKeyPress);
        Assert.Equal(1, action.UndoCount);
        Assert.Equal(0, action.RedoCount);

        // Ctrl+Y -> Redo.
        var redoYArgs = new KeyEventArgs(Keys.Control | Keys.Y);
        Assert.True(AssetEditorShortcutRouter.TryDispatchUndoRedoKeyDown(redoYArgs, isTextInputFocused: false, undoBuffer));
        Assert.True(redoYArgs.Handled);
        Assert.True(redoYArgs.SuppressKeyPress);
        Assert.Equal(1, action.RedoCount);

        // Undo again, then Ctrl+Shift+Z -> Redo.
        Assert.True(AssetEditorShortcutRouter.TryDispatchUndoRedoKeyDown(new KeyEventArgs(Keys.Control | Keys.Z), isTextInputFocused: false, undoBuffer));
        Assert.Equal(2, action.UndoCount);

        var redoShiftZArgs = new KeyEventArgs(Keys.Control | Keys.Shift | Keys.Z);
        Assert.True(AssetEditorShortcutRouter.TryDispatchUndoRedoKeyDown(redoShiftZArgs, isTextInputFocused: false, undoBuffer));
        Assert.True(redoShiftZArgs.Handled);
        Assert.True(redoShiftZArgs.SuppressKeyPress);
        Assert.Equal(2, action.RedoCount);

        // Already-handled, unrelated, and null-buffer cases are ignored.
        var handledArgs = new KeyEventArgs(Keys.Control | Keys.Z) { Handled = true };
        Assert.False(AssetEditorShortcutRouter.TryDispatchUndoRedoKeyDown(handledArgs, isTextInputFocused: false, undoBuffer));
        Assert.Equal(2, action.UndoCount);

        var unrelatedArgs = new KeyEventArgs(Keys.Control | Keys.S);
        Assert.False(AssetEditorShortcutRouter.TryDispatchUndoRedoKeyDown(unrelatedArgs, isTextInputFocused: false, undoBuffer));
        Assert.False(unrelatedArgs.Handled);

        var nullBufferArgs = new KeyEventArgs(Keys.Control | Keys.Z);
        Assert.False(AssetEditorShortcutRouter.TryDispatchUndoRedoKeyDown(nullBufferArgs, isTextInputFocused: false, undoBuffer: null));
        Assert.False(nullBufferArgs.Handled);
    }

    [Fact]
    public void NotifyAssetsChanged_WithPropertyChangeBatch_CoalescesTransformScanListViewAndStateNotifications()
    {
        var harness = new BatchedMultiEditHarness("batch_single_archive");
        const int markerCount = 20;
        const int selectedCount = 8;

        var markers = new List<AssetHost>(markerCount);
        for (int i = 0; i < markerCount; i++)
        {
            uint markerId = 0x81000001u + (uint)i;
            markers.Add(harness.AddEvilHopHost(new MarkerAsset
            {
                Id = new AssetId(markerId),
                Name = $"MRKR_{i}",
                Position = new NumVector3(i * 2f, 5f, 0f)
            }));
        }

        // Attach a positional SFX to each selected marker so transform scan must discover all of them.
        for (int i = 0; i < selectedCount; i++)
        {
            harness.AddEvilHopHost(new SoundFXAsset
            {
                Id = new AssetId(0x82000001u + (uint)i),
                Name = $"SFX_{i}",
                Positional = true,
                PlayFromEntity = true,
                AttachId = new AssetId(markers[i].AssetID)
            });
        }

        var selectedHosts = markers.Take(selectedCount).ToArray();
        var session = new MultiAssetEditorSession(selectedHosts, harness.Archive);
        var editorMap = new Dictionary<Archive, BatchedMultiEditHarness>(ReferenceEqualityComparer.Instance)
        {
            [harness.Archive] = harness
        };

        InternalMultiAssetEditor.NotifyAssetsChanged(
            session.AssetHosts,
            host => session.TryGetOwnerArchive(host, out var owner) && editorMap.TryGetValue(owner, out var h) ? h : null,
            h => h.BeginTransactionScope(),
            h => h.BeginPropertyChangeBatch());

        Assert.Equal(selectedCount, harness.UndoFlushCount);
        Assert.Equal(0, harness.UndoFlushesOutsideTransaction);
        Assert.Equal(1, harness.TransformScanCount);
        Assert.Equal(markerCount + selectedCount, harness.TransformScanHostVisits);
        Assert.Equal(selectedCount, harness.LastDependentTransformCount);
        Assert.Equal(1, harness.ListViewBatchUpdateCount);
        Assert.Equal(selectedCount, harness.LastListViewUpdatedHostCount);
        Assert.Equal(1, harness.ArchiveStateChangedCount);
        Assert.Equal(1, harness.FlushesInsideTransaction);
        Assert.False(harness.IsTransactionActive);
        Assert.False(harness.BatchCoordinator.IsBatchActive);

        // Verify scope ordering: tx:begin -> batch:begin -> flush -> batch:end -> tx:end
        Assert.Equal(
            ["tx:begin", "batch:begin", "batch:flush", "batch:end", "tx:end"],
            harness.LifecycleLog);

        session.DetachAll();
    }

    [Fact]
    public void CreatePropertyChangeNotifier_WithPropertyChangeBatch_GroupsMultipleArchivesAndHandlesUnownedFallback()
    {
        var harnessA = new BatchedMultiEditHarness("archive_a");
        var harnessB = new BatchedMultiEditHarness("archive_b");
        var untouched = new BatchedMultiEditHarness("archive_untouched");

        var hostA1 = harnessA.AddEvilHopHost(new MarkerAsset
        {
            Id = new AssetId(0x83000001u),
            Name = "A_MRKR_1",
            Position = new NumVector3(1f, 2f, 3f)
        });
        var hostA2 = harnessA.AddLegacyTrigHost(0x83000002u, "A_TRIG_2");
        var hostB1 = harnessB.AddEvilHopHost(new MarkerAsset
        {
            Id = new AssetId(0x84000001u),
            Name = "B_MRKR_1",
            Position = new NumVector3(4f, 5f, 6f)
        });
        var hostB2 = harnessB.AddEvilHopHost(new MarkerAsset
        {
            Id = new AssetId(0x84000002u),
            Name = "B_MRKR_2",
            Position = new NumVector3(7f, 8f, 9f)
        });
        var unownedHost = CreateEvilHopSlideHost(0x85000001u, "UNOWNED_SLIDE");

        var unownedEvents = new List<bool>();
        unownedHost.AssetPropertyChanged += hard => unownedEvents.Add(hard);

        var sessionHosts = new[] { hostA1, hostB1, unownedHost, hostA2, hostB2 };
        var sessionArchives = new[] { harnessA.Archive, harnessB.Archive, null, harnessA.Archive, harnessB.Archive };
        int sessionRefreshCount = 0;
        var session = new MultiAssetEditorSession(sessionHosts, sessionArchives, () => sessionRefreshCount++);

        var editorMap = new Dictionary<Archive, BatchedMultiEditHarness>(ReferenceEqualityComparer.Instance)
        {
            [harnessA.Archive] = harnessA,
            [harnessB.Archive] = harnessB,
            [untouched.Archive] = untouched
        };

        int invalidateCount = 0;
        int gridRefreshCount = 0;
        var notifier = InternalMultiAssetEditor.CreatePropertyChangeNotifier(
            session.AssetHosts,
            host => session.TryGetOwnerArchive(host, out var owner) && editorMap.TryGetValue(owner, out var h) ? h : null,
            h => h.BeginTransactionScope(),
            invalidatePlacementCache: () => invalidateCount++,
            refreshGrid: () => gridRefreshCount++,
            suppressSelfRefresh: session.SuppressNotifications,
            beginPropertyChangeBatch: h => h.BeginPropertyChangeBatch());

        notifier.NotifyPropertyChanged();

        // Archive A: 2 hosts coalesced into 1 batch and 1 transaction (all hard == false).
        Assert.Equal(2, harnessA.UndoFlushCount);
        Assert.Equal(0, harnessA.UndoFlushesOutsideTransaction);
        Assert.Equal(1, harnessA.TransformScanCount);
        Assert.Equal(1, harnessA.ListViewBatchUpdateCount);
        Assert.Equal(2, harnessA.LastListViewUpdatedHostCount);
        Assert.Equal(1, harnessA.ArchiveStateChangedCount);
        Assert.All(harnessA.RecordedHardFlags, hard => Assert.False(hard));

        // Archive B: 2 hosts coalesced into 1 batch and 1 transaction (all hard == false).
        Assert.Equal(2, harnessB.UndoFlushCount);
        Assert.Equal(0, harnessB.UndoFlushesOutsideTransaction);
        Assert.Equal(1, harnessB.TransformScanCount);
        Assert.Equal(1, harnessB.ListViewBatchUpdateCount);
        Assert.Equal(2, harnessB.LastListViewUpdatedHostCount);
        Assert.Equal(1, harnessB.ArchiveStateChangedCount);
        Assert.All(harnessB.RecordedHardFlags, hard => Assert.False(hard));

        // Untouched archive did zero work.
        Assert.Equal(0, untouched.UndoFlushCount);
        Assert.Equal(0, untouched.TransformScanCount);
        Assert.Equal(0, untouched.ListViewBatchUpdateCount);
        Assert.Equal(0, untouched.ArchiveStateChangedCount);

        // Unowned host notified once with hard == true outside any archive batch.
        Assert.Equal([true], unownedEvents);

        // Post-notification callbacks ran once; self-refresh was suppressed.
        Assert.Equal(1, invalidateCount);
        Assert.Equal(1, gridRefreshCount);
        Assert.Equal(0, sessionRefreshCount);
        Assert.False(session.IsSuppressingNotifications);

        session.DetachAll();
    }

    [Fact]
    public void NotifyAssetsChanged_WhenNotificationThrows_DisposesBatchBeforeTransactionAndFlushesPriorHosts()
    {
        var harness = new BatchedMultiEditHarness("exception_safety");
        var host1 = harness.AddEvilHopHost(new MarkerAsset
        {
            Id = new AssetId(0x86000001u),
            Name = "EX_MRKR_1",
            Position = new NumVector3(1f, 0f, 0f)
        });
        var host2 = harness.AddEvilHopHost(new MarkerAsset
        {
            Id = new AssetId(0x86000002u),
            Name = "EX_MRKR_2",
            Position = new NumVector3(2f, 0f, 0f)
        });
        var host3 = harness.AddEvilHopHost(new MarkerAsset
        {
            Id = new AssetId(0x86000003u),
            Name = "EX_MRKR_3",
            Position = new NumVector3(3f, 0f, 0f)
        });

        host3.AssetPropertyChanged += _ => throw new InvalidOperationException("Simulated listener failure");

        var ex = Assert.Throws<InvalidOperationException>((Action)(() =>
            InternalMultiAssetEditor.NotifyAssetsChanged(
                [host1, host2, host3],
                _ => harness,
                h => h.BeginTransactionScope(),
                h => h.BeginPropertyChangeBatch())));

        Assert.Equal("Simulated listener failure", ex.Message);

        // Both scopes disposed in reverse order (batch flushed & closed before transaction ended).
        Assert.False(harness.BatchCoordinator.IsBatchActive);
        Assert.False(harness.IsTransactionActive);
        Assert.Equal(
            ["tx:begin", "batch:begin", "batch:flush", "batch:end", "tx:end"],
            harness.LifecycleLog);

        // Hosts notified before the exception were flushed; host3 also recorded before throwing listener ran.
        Assert.Equal(1, harness.TransformScanCount);
        Assert.Equal(1, harness.ListViewBatchUpdateCount);
        Assert.Equal(1, harness.ArchiveStateChangedCount);
        Assert.Equal(1, harness.FlushesInsideTransaction);
        Assert.Equal(0, harness.UndoFlushesOutsideTransaction);
        Assert.True(harness.LastListViewUpdatedHostCount >= 2);
    }

    [Fact]
    public void TryGetOwnerArchive_IndexedLookup_PreservesFirstSlotWins_WrapperFallback_AndUpdatesOnTryRebind()
    {
        var archiveA = CreateArchive();
        var archiveB = CreateArchive();

        var legacyHost = CreateLegacyTrigHost(0x87000001u, "OWNER_TRIG");
        var evilHost = CreateEvilHopSlideHost(0x87000002u, "OWNER_SLIDE");
        var dupHost = CreateEvilHopSlideHost(0x87000003u, "DUP_SLIDE");
        var dupNullFirstHost = CreateEvilHopSlideHost(0x87000004u, "DUP_NULL_FIRST");
        var unownedHost = CreateEvilHopSlideHost(0x87000005u, "UNOWNED_HOST");

        var session = new MultiAssetEditorSession(
            [legacyHost, evilHost, dupHost, dupHost, dupNullFirstHost, dupNullFirstHost, unownedHost],
            [archiveA, archiveB, archiveA, archiveB, null, archiveB, null]);

        // Direct reference lookup returns expected owners.
        Assert.True(session.TryGetOwnerArchive(legacyHost, out var foundLegacy));
        Assert.Same(archiveA, foundLegacy);

        Assert.True(session.TryGetOwnerArchive(evilHost, out var foundEvil));
        Assert.Same(archiveB, foundEvil);

        // First-slot-wins semantics for duplicate AssetHost references (both owned and null-first).
        Assert.True(session.TryGetOwnerArchive(dupHost, out var foundDup));
        Assert.Same(archiveA, foundDup);

        Assert.False(session.TryGetOwnerArchive(dupNullFirstHost, out var foundDupNull));
        Assert.Null(foundDupNull);

        Assert.False(session.TryGetOwnerArchive(unownedHost, out var foundUnowned));
        Assert.Null(foundUnowned);

        Assert.False(session.TryGetOwnerArchive(null, out var foundNull));
        Assert.Null(foundNull);

        // Wrapper fallback: distinct AssetHost wrapping same underlying LegacyAsset or EvilHopAsset.
        var legacyWrapper = AssetHost.FromLegacy(legacyHost.LegacyAsset, Platform.GameCube, legacyHost.LegacyAsset.alignment);
        Assert.True(session.TryGetOwnerArchive(legacyWrapper, out var foundLegacyWrapper));
        Assert.Same(archiveA, foundLegacyWrapper);

        var evilWrapper = AssetHost.FromEvilHop(evilHost.EvilHopAsset, GameVersion.Incredibles, Platform.GameCube);
        Assert.True(session.TryGetOwnerArchive(evilWrapper, out var foundEvilWrapper));
        Assert.Same(archiveB, foundEvilWrapper);

        // Distinct instance with colliding AssetID does not match.
        var collidingHost = CreateEvilHopSlideHost(0x87000002u, "COLLIDING_SLIDE");
        Assert.False(session.TryGetOwnerArchive(collidingHost, out var foundColliding));
        Assert.Null(foundColliding);

        // Rebind first slot of duplicate host -> replacement maps to archiveA, remaining duplicate slot exposes archiveB.
        var dupAReplacement = CreateEvilHopSlideHost(0x87000003u, "DUP_SLIDE_A_NEW");
        Assert.True(session.TryRebind(archiveA, dupAReplacement));
        Assert.True(session.TryGetOwnerArchive(dupAReplacement, out var foundDupReplacement));
        Assert.Same(archiveA, foundDupReplacement);
        Assert.True(session.TryGetOwnerArchive(dupHost, out var foundDupAfterRebind));
        Assert.Same(archiveB, foundDupAfterRebind);

        // Rebind non-duplicate slot -> old host is removed from index, new host and its wrapper resolve to archiveB.
        var evilReplacement = CreateEvilHopSlideHost(0x87000002u, "OWNER_SLIDE_NEW");
        Assert.True(session.TryRebind(archiveB, evilReplacement));
        Assert.False(session.TryGetOwnerArchive(evilHost, out var foundOldEvil));
        Assert.Null(foundOldEvil);
        Assert.True(session.TryGetOwnerArchive(evilReplacement, out var foundNewEvil));
        Assert.Same(archiveB, foundNewEvil);

        var evilReplacementWrapper = AssetHost.FromEvilHop(evilReplacement.EvilHopAsset, GameVersion.Incredibles, Platform.GameCube);
        Assert.True(session.TryGetOwnerArchive(evilReplacementWrapper, out var foundNewEvilWrapper));
        Assert.Same(archiveB, foundNewEvilWrapper);

        session.DetachAll();
    }

    private sealed class BatchedMultiEditHarness
    {
        private readonly int layerIndex;
        private readonly Dictionary<AssetHost, Action> subscriptions = new(ReferenceEqualityComparer.Instance);

        public Archive Archive { get; }
        public AssetPropertyChangeBatchCoordinator BatchCoordinator { get; } = new();
        public List<string> LifecycleLog { get; } = [];
        public List<bool> RecordedHardFlags { get; } = [];
        public bool IsTransactionActive { get; private set; }
        public int UndoFlushCount { get; private set; }
        public int UndoFlushesOutsideTransaction { get; private set; }
        public int TransformScanCount { get; private set; }
        public long TransformScanHostVisits { get; private set; }
        public int LastDependentTransformCount { get; private set; }
        public int ListViewBatchUpdateCount { get; private set; }
        public int LastListViewUpdatedHostCount { get; private set; }
        public int ArchiveStateChangedCount { get; private set; }
        public int FlushesInsideTransaction { get; private set; }

        public BatchedMultiEditHarness(string name)
        {
            Archive = new Archive(
                Platform.GameCube,
                GameVersion.BFBB,
                new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                name,
                autoLayers: false,
                addDefaultAssets: false,
                subscriptions: false,
                host: HeadlessArchiveHost.Instance);
            layerIndex = Archive.AddLayer();
        }

        public AssetHost AddEvilHopHost(EvilHop.Assets.Asset asset)
        {
            var host = AssetHost.FromEvilHop(asset, Archive.Game, Archive.Platform);
            Archive.AddNewAssetHost(host, layerIndex);
            ArchiveEditor.TrackHostPropertySubscription(subscriptions, host, OnAssetPropertyChanged);
            return host;
        }

        public AssetHost AddLegacyTrigHost(uint assetId, string name)
        {
            var trig = new DynaEnemyIN2Rat(name, Vector3.Zero) { assetID = assetId };
            var host = AssetHost.FromLegacy(trig, Archive.Platform, trig.alignment);
            Archive.AddNewAssetHost(host, layerIndex);
            ArchiveEditor.TrackHostPropertySubscription(subscriptions, host, OnAssetPropertyChanged);
            return host;
        }

        public IDisposable BeginTransactionScope() =>
            new TransactionScope(
                () =>
                {
                    IsTransactionActive = true;
                    LifecycleLog.Add("tx:begin");
                },
                () =>
                {
                    IsTransactionActive = false;
                    LifecycleLog.Add("tx:end");
                });

        public IDisposable BeginPropertyChangeBatch()
        {
            LifecycleLog.Add("batch:begin");
            var inner = BatchCoordinator.BeginBatch(FlushCoalescedPropertyChanges);
            return new CallbackDisposable(() =>
            {
                inner.Dispose();
                LifecycleLog.Add("batch:end");
            });
        }

        private void OnAssetPropertyChanged(AssetHost host, bool hard)
        {
            if (host == null)
                return;

            UndoFlushCount++;
            RecordedHardFlags.Add(hard);
            if (!IsTransactionActive)
                UndoFlushesOutsideTransaction++;

            if (BatchCoordinator.TryRecord(host))
                return;

            var adapter = DefaultAssetTransformAdapterFactory.Instance.CreateTransformAdapter(host);
            if (adapter != null && adapter.IsPositionable)
            {
                var movedAssetIDs = new HashSet<uint> { host.AssetID };
                var movedMarkerIDs = adapter.IsMarker ? new HashSet<uint> { host.AssetID } : new HashSet<uint>();
                RefreshReferencedTransformMatrices(movedAssetIDs, movedMarkerIDs);
            }

            ListViewBatchUpdateCount++;
            LastListViewUpdatedHostCount = 1;
            ArchiveStateChangedCount++;
        }

        private void FlushCoalescedPropertyChanges(
            IReadOnlyCollection<AssetHost> updatedHosts,
            IReadOnlySet<uint> movedAssetIDs,
            IReadOnlySet<uint> movedMarkerIDs)
        {
            if (updatedHosts == null || updatedHosts.Count == 0)
                return;

            LifecycleLog.Add("batch:flush");
            if (IsTransactionActive)
                FlushesInsideTransaction++;

            if (movedAssetIDs != null && movedAssetIDs.Count > 0)
                RefreshReferencedTransformMatrices(movedAssetIDs, movedMarkerIDs);

            ListViewBatchUpdateCount++;
            LastListViewUpdatedHostCount = updatedHosts.Count;
            ArchiveStateChangedCount++;
        }

        private void RefreshReferencedTransformMatrices(IReadOnlySet<uint> movedAssetIDs, IReadOnlySet<uint> movedMarkerIDs)
        {
            TransformScanCount++;
            var dependents = new List<AssetHost>();
            var countingHosts = new CountingEnumerable<AssetHost>(Archive.Hosts);
            GizmoTransformMath.CollectReferencedTransformHosts(countingHosts, movedAssetIDs, movedMarkerIDs, dependents);
            TransformScanHostVisits += countingHosts.Visits;
            LastDependentTransformCount = dependents.Count;
        }
    }

    private sealed class CountingEnumerable<T>(IEnumerable<T> source) : IEnumerable<T>
    {
        public long Visits { get; private set; }

        public IEnumerator<T> GetEnumerator()
        {
            foreach (var item in source)
            {
                Visits++;
                yield return item;
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class CallbackDisposable(Action onDispose) : IDisposable
    {
        private Action onDispose = onDispose;

        public void Dispose()
        {
            var action = onDispose;
            onDispose = null;
            action?.Invoke();
        }
    }
}
