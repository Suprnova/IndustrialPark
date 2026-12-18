using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Undo;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Windows.Forms;
using Xunit;
using LegacyAsset = IndustrialPark.Assets.Asset;

namespace IndustrialParkTest;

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
        var trig = new AssetTRIG(name, Vector3.Zero, AssetTemplate.Box_Trigger);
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
        Assert.False(AssetEditorManager.TryDispatchUndoRedoKeyDown(textUndoArgs, isTextInputFocused: true, undoBuffer));
        Assert.False(textUndoArgs.Handled);
        Assert.False(textUndoArgs.SuppressKeyPress);
        Assert.Equal(0, action.UndoCount);

        var textRedoArgs = new KeyEventArgs(Keys.Control | Keys.Y);
        Assert.False(AssetEditorManager.TryDispatchUndoRedoKeyDown(textRedoArgs, isTextInputFocused: true, undoBuffer));
        Assert.False(textRedoArgs.Handled);
        Assert.Equal(0, action.RedoCount);

        // Ctrl+Z -> Undo (also works via HandleEditorKeyDown when editor is null).
        var undoArgs = new KeyEventArgs(Keys.Control | Keys.Z);
        AssetEditorManager.HandleEditorKeyDown(null, undoArgs, undoBuffer);
        Assert.True(undoArgs.Handled);
        Assert.True(undoArgs.SuppressKeyPress);
        Assert.Equal(1, action.UndoCount);
        Assert.Equal(0, action.RedoCount);

        // Ctrl+Y -> Redo.
        var redoYArgs = new KeyEventArgs(Keys.Control | Keys.Y);
        Assert.True(AssetEditorManager.TryDispatchUndoRedoKeyDown(redoYArgs, isTextInputFocused: false, undoBuffer));
        Assert.True(redoYArgs.Handled);
        Assert.True(redoYArgs.SuppressKeyPress);
        Assert.Equal(1, action.RedoCount);

        // Undo again, then Ctrl+Shift+Z -> Redo.
        Assert.True(AssetEditorManager.TryDispatchUndoRedoKeyDown(new KeyEventArgs(Keys.Control | Keys.Z), isTextInputFocused: false, undoBuffer));
        Assert.Equal(2, action.UndoCount);

        var redoShiftZArgs = new KeyEventArgs(Keys.Control | Keys.Shift | Keys.Z);
        Assert.True(AssetEditorManager.TryDispatchUndoRedoKeyDown(redoShiftZArgs, isTextInputFocused: false, undoBuffer));
        Assert.True(redoShiftZArgs.Handled);
        Assert.True(redoShiftZArgs.SuppressKeyPress);
        Assert.Equal(2, action.RedoCount);

        // Already-handled, unrelated, and null-buffer cases are ignored.
        var handledArgs = new KeyEventArgs(Keys.Control | Keys.Z) { Handled = true };
        Assert.False(AssetEditorManager.TryDispatchUndoRedoKeyDown(handledArgs, isTextInputFocused: false, undoBuffer));
        Assert.Equal(2, action.UndoCount);

        var unrelatedArgs = new KeyEventArgs(Keys.Control | Keys.S);
        Assert.False(AssetEditorManager.TryDispatchUndoRedoKeyDown(unrelatedArgs, isTextInputFocused: false, undoBuffer));
        Assert.False(unrelatedArgs.Handled);

        var nullBufferArgs = new KeyEventArgs(Keys.Control | Keys.Z);
        Assert.False(AssetEditorManager.TryDispatchUndoRedoKeyDown(nullBufferArgs, isTextInputFocused: false, undoBuffer: null));
        Assert.False(nullBufferArgs.Handled);
    }
}
