using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using Xunit;
using Asset = IndustrialPark.Assets.Asset;

namespace IndustrialParkTest;

public class SoundTableSyncCoordinatorTests
{
    private static Archive CreateHeadlessArchive(GameVersion game = GameVersion.BFBB, Platform platform = Platform.Xbox)
    {
        var archive = new Archive(
            platform,
            game,
            DateTime.UnixEpoch,
            "SOUND_TABLE_SYNC_TEST",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: HeadlessArchiveHost.Instance);
        archive.AddLayer(LayerType.Default);
        return archive;
    }

    private static AssetHost AddLegacyHost(Archive archive, Asset asset)
    {
        asset.SetGame(archive.Game);
        AssetHost host = AssetHost.FromLegacy(asset, archive.Platform);
        archive.AddNewAssetHost(host, 0);
        return host;
    }

    private static Asset CreateLegacySndi(Platform platform, GameVersion game, string name) =>
        platform switch
        {
            Platform.Xbox => new AssetSNDI_XBOX(name),
            Platform.PlayStation2 => new AssetSNDI_PS2(name),
            Platform.GameCube when game >= GameVersion.Incredibles => new AssetSNDI_GCN_V2(name),
            _ => new AssetSNDI_GCN_V1(name),
        };

    [Fact]
    public void Constructor_ThrowsOnNullArguments_AndIdentifiesTrackedTableTypes()
    {
        var archive = CreateHeadlessArchive();

        Assert.Throws<ArgumentNullException>(() => new SoundTableSyncCoordinator(null, () => { }));
        Assert.Throws<ArgumentNullException>(() => new SoundTableSyncCoordinator(archive, null));

        Assert.True(SoundTableSyncCoordinator.IsTrackedTableType(AssetType.SoundInfo));

        Assert.False(SoundTableSyncCoordinator.IsTrackedTableType(AssetType.Sound));
        Assert.False(SoundTableSyncCoordinator.IsTrackedTableType(AssetType.StreamingSound));
        Assert.False(SoundTableSyncCoordinator.IsTrackedTableType(AssetType.PipeInfoTable));
        Assert.False(SoundTableSyncCoordinator.IsTrackedTableType(AssetType.LODTable));
        Assert.False(SoundTableSyncCoordinator.IsTrackedTableType(AssetType.CollisionTable));
        Assert.False(SoundTableSyncCoordinator.IsTrackedTableType(AssetType.SimpleShadowTable));
        Assert.False(SoundTableSyncCoordinator.IsTrackedTableType(AssetType.JawDataTable));
    }

    [Theory]
    [InlineData(true, Platform.Xbox, GameVersion.BFBB)]
    [InlineData(false, Platform.Xbox, GameVersion.BFBB)]
    [InlineData(true, Platform.GameCube, GameVersion.BFBB)]
    [InlineData(false, Platform.GameCube, GameVersion.BFBB)]
    [InlineData(true, Platform.PlayStation2, GameVersion.BFBB)]
    [InlineData(false, Platform.PlayStation2, GameVersion.BFBB)]
    public void Coordinator_TracksExistingAndAddedSndiHosts_IgnoresNonSndiHosts_AndForwardsPropertyChanges(
        bool useEvilHop,
        Platform platform,
        GameVersion game)
    {
        var archive = CreateHeadlessArchive(game, platform);
        AssetHost initialSndiHost = useEvilHop
            ? archive.TableManager.GetSNDIHost(create: true)
            : AddLegacyHost(archive, CreateLegacySndi(platform, game, "initial_sndi"));

        Assert.Equal(useEvilHop, initialSndiHost.IsEvilHopBacked);

        int notificationCount = 0;
        using var coordinator = new SoundTableSyncCoordinator(archive, () => notificationCount++);

        Assert.Equal(1, coordinator.TrackedHostCount);
        Assert.Equal(0, notificationCount);

        // Existing SNDI host property change fires notification via dual-path wiring.
        if (useEvilHop)
            initialSndiHost.NotifyAssetChanged(false);
        else
            initialSndiHost.LegacyAsset.InvokePropertyChanged(false);

        Assert.Equal(1, notificationCount);

        // Non-SNDI hosts (e.g., LODT, Sound) must not be tracked or trigger notifications.
        AssetHost lodtHost = archive.TableManager.GetLODTHost(create: true);
        lodtHost.NotifyAssetChanged(true);
        var sound = new AssetSound("ignored_sound", AssetType.Sound, game, platform, [1, 2, 3, 4]);
        AddLegacyHost(archive, sound);
        sound.InvokePropertyChanged(true);

        Assert.Equal(1, coordinator.TrackedHostCount);
        Assert.Equal(1, notificationCount);

        // Removing the SNDI host untracks it, notifies, and detaches old subscriptions.
        archive.RemoveAsset(initialSndiHost.AssetID);
        Assert.Equal(0, coordinator.TrackedHostCount);
        Assert.Equal(2, notificationCount);

        if (useEvilHop)
            initialSndiHost.NotifyAssetChanged(true);
        else
            initialSndiHost.LegacyAsset.InvokePropertyChanged(true);
        Assert.Equal(2, notificationCount);

        // Adding a new SNDI host tracks it and forwards subsequent property changes.
        AssetHost addedSndiHost = useEvilHop
            ? archive.TableManager.GetSNDIHost(create: true)
            : AddLegacyHost(archive, CreateLegacySndi(platform, game, "added_sndi"));

        Assert.Equal(1, coordinator.TrackedHostCount);
        Assert.Equal(3, notificationCount);

        if (useEvilHop)
            addedSndiHost.NotifyAssetChanged(false);
        else
            addedSndiHost.LegacyAsset.InvokePropertyChanged(false);
        Assert.Equal(4, notificationCount);
    }

    [Theory]
    [InlineData(Platform.Xbox, GameVersion.BFBB)]
    [InlineData(Platform.GameCube, GameVersion.BFBB)]
    public void Coordinator_HostReplacementViaSetAssetData_RewiresAndDetachesOldHost(Platform platform, GameVersion game)
    {
        var archive = CreateHeadlessArchive(game, platform);
        AssetHost originalHost = archive.TableManager.GetSNDIHost(create: true);
        byte[] snapshot = originalHost.ToAssetRecord().Data;

        int notificationCount = 0;
        using var coordinator = new SoundTableSyncCoordinator(archive, () => notificationCount++);

        archive.SetAssetData(originalHost.AssetID, snapshot, archive.Game, archive.Platform);

        AssetHost replacedHost = archive.TableManager.GetSNDIHost(create: false);
        Assert.NotNull(replacedHost);
        Assert.NotSame(originalHost, replacedHost);
        Assert.Equal(1, coordinator.TrackedHostCount);
        Assert.True(notificationCount > 0);

        // Old host must be unsubscribed.
        int countBefore = notificationCount;
        originalHost.NotifyAssetChanged(true);
        Assert.Equal(countBefore, notificationCount);

        // Replacement host must be subscribed.
        replacedHost.NotifyAssetChanged(false);
        Assert.Equal(countBefore + 1, notificationCount);
    }

    [Theory]
    [InlineData(Platform.Xbox, GameVersion.BFBB)]
    [InlineData(Platform.GameCube, GameVersion.BFBB)]
    [InlineData(Platform.PlayStation2, GameVersion.BFBB)]
    public void Coordinator_LegacyHostReplacement_RewiresAndDetachesOldLegacyAsset(Platform platform, GameVersion game)
    {
        var archive = CreateHeadlessArchive(game, platform);
        Asset originalLegacy = CreateLegacySndi(platform, game, "legacy_sndi_replace");
        AssetHost originalHost = AddLegacyHost(archive, originalLegacy);

        int notificationCount = 0;
        using var coordinator = new SoundTableSyncCoordinator(archive, () => notificationCount++);

        Asset replacementLegacy = CreateLegacySndi(platform, game, "legacy_sndi_replace");
        replacementLegacy.assetID = originalHost.AssetID;
        replacementLegacy.SetGame(archive.Game);
        AssetHost replacementHost = AssetHost.FromLegacy(replacementLegacy, archive.Platform);
        archive.AddNewAssetHost(replacementHost, 0);

        Assert.Equal(1, coordinator.TrackedHostCount);
        Assert.True(notificationCount > 0);

        // Old legacy asset must be unsubscribed.
        int countBefore = notificationCount;
        originalLegacy.InvokePropertyChanged(true);
        Assert.Equal(countBefore, notificationCount);

        // Replacement legacy asset must be subscribed.
        replacementLegacy.InvokePropertyChanged(false);
        Assert.Equal(countBefore + 1, notificationCount);
    }

    [Fact]
    public void Coordinator_SuppressNotifications_SupportsReentrantNestedScopes_AndTracksHostsCreatedWhileSuppressed()
    {
        var archive = CreateHeadlessArchive(GameVersion.BFBB, Platform.Xbox);

        int notificationCount = 0;
        using var coordinator = new SoundTableSyncCoordinator(archive, () => notificationCount++);

        AssetHost createdSndiHost;
        using (IDisposable outerScope = coordinator.SuppressNotifications())
        {
            using (IDisposable innerScope = coordinator.SuppressNotifications())
            {
                createdSndiHost = archive.TableManager.GetSNDIHost(create: true);
                createdSndiHost.NotifyAssetChanged(false);

                // Double-dispose of inner scope must not underflow outer scope.
                innerScope.Dispose();
            }

            // Still suppressed by outer scope.
            createdSndiHost.NotifyAssetChanged(false);
            Assert.Equal(0, notificationCount);
        }

        Assert.Equal(1, coordinator.TrackedHostCount);
        Assert.Equal(0, notificationCount);

        // Host created during suppression must still be tracked once suppression ends.
        createdSndiHost.NotifyAssetChanged(false);
        Assert.Equal(1, notificationCount);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Coordinator_Dispose_UnsubscribesAllArchiveAndHostHandlers_AndIsIdempotent(bool useEvilHop)
    {
        var archive = CreateHeadlessArchive(GameVersion.BFBB, Platform.Xbox);
        AssetHost sndiHost = useEvilHop
            ? archive.TableManager.GetSNDIHost(create: true)
            : AddLegacyHost(archive, new AssetSNDI_XBOX("sndi_dispose"));

        int notificationCount = 0;
        var coordinator = new SoundTableSyncCoordinator(archive, () => notificationCount++);

        coordinator.Dispose();
        coordinator.Dispose(); // Idempotent.
        Assert.Equal(0, coordinator.TrackedHostCount);

        // SuppressNotifications after Dispose returns a safe no-op scope.
        using (coordinator.SuppressNotifications())
        {
        }

        // No leaked callbacks on property changes, removals, or additions.
        if (useEvilHop)
            sndiHost.NotifyAssetChanged(true);
        else
            sndiHost.LegacyAsset.InvokePropertyChanged(true);

        archive.RemoveAsset(sndiHost.AssetID);
        archive.TableManager.GetSNDIHost(create: true);

        Assert.Equal(0, notificationCount);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Coordinator_ArchiveDispose_UntracksWithoutEmittingRemovalNotification(bool useEvilHop)
    {
        var archive = CreateHeadlessArchive(GameVersion.BFBB, Platform.Xbox);
        if (useEvilHop)
            archive.TableManager.GetSNDIHost(create: true);
        else
            AddLegacyHost(archive, new AssetSNDI_XBOX("sndi_archive_dispose"));

        int notificationCount = 0;
        using var coordinator = new SoundTableSyncCoordinator(archive, () => notificationCount++);

        Assert.Equal(1, coordinator.TrackedHostCount);

        archive.Dispose();

        Assert.Equal(0, notificationCount);
        Assert.Equal(0, coordinator.TrackedHostCount);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RoundTripUndoAndExternalEdit_XboxSoundInfo_ReloadsSnapshotDurationAndPreventsStaleOverwrite(bool useEvilHop)
    {
        var archive = CreateHeadlessArchive(GameVersion.BFBB, Platform.Xbox);
        var sound = new AssetSound("xbox_sfx", AssetType.Sound, GameVersion.BFBB, Platform.Xbox, new byte[88200]);
        AddLegacyHost(archive, sound);

        AssetHost sndiHost;
        if (useEvilHop)
        {
            sndiHost = archive.TableManager.GetSNDIHost(create: true);
            Assert.True(sndiHost.TryGetEvilHopAsset(out SoundInfoAsset evilSndi));
            evilSndi.Effects.Add(new SoundInfoAsset.WaveHeader
            {
                SoundAssetId = new AssetId(sound.assetID),
                Format = (SoundInfoAsset.WaveHeader.WaveFormat)1,
                ChannelCount = 1,
                SampleRate = 44100,
                AverageBytesPerSecond = 44100,
                BlockAlign = 2,
                BitsPerSample = 16,
                DataSize = 88200,
                Playback = (SoundInfoAsset.WaveHeader.PlaybackMode)0,
            });
        }
        else
        {
            var legacySndi = new AssetSNDI_XBOX("legacy_xbox_sndi")
            {
                Entries_SND =
                [
                    new EntrySoundInfo_XBOX
                    {
                        Sound = sound.assetID,
                        wFormatTag = XboxFormat.PCM,
                        nChannels = 1,
                        nSamplesPerSec = 44100,
                        nAvgBytesPerSec = 44100,
                        nBlockAlign = 2,
                        wBitsPerSample = 16,
                        dataSize = 88200,
                    }
                ]
            };
            sndiHost = AddLegacyHost(archive, legacySndi);
        }

        SoundInfoDisplaySnapshot currentSnapshot = SoundEditorCoordinator.BuildDisplaySnapshot(sndiHost, sound);
        Assert.Equal(TimeSpan.FromSeconds(2.0), currentSnapshot.Duration);

        int refreshCount = 0;
        using var coordinator = new SoundTableSyncCoordinator(archive, () =>
        {
            refreshCount++;
            currentSnapshot = SoundEditorCoordinator.BuildDisplaySnapshot(
                SoundEditorCoordinator.TryGetSndiHost(archive),
                sound);
        });

        byte[] beforeEditSnapshot = sndiHost.ToAssetRecord().Data;

        // Local edit changes dataSize to 176400 (4.0s) inside suppression scope -> no duplicate coordinator refresh.
        var editedWrapper = Assert.IsType<SoundInfoXboxWrapper>(currentSnapshot.SelectedObject);
        editedWrapper.dataSize = 176400;
        using (coordinator.SuppressNotifications())
        {
            Assert.True(SoundEditorCoordinator.TryApplySoundInfoEdit(archive, sound, editedWrapper));
        }
        Assert.Equal(0, refreshCount);

        // Local post-edit refresh updates duration label to 4.0s.
        currentSnapshot = SoundEditorCoordinator.BuildDisplaySnapshot(SoundEditorCoordinator.TryGetSndiHost(archive), sound);
        Assert.Equal(TimeSpan.FromSeconds(4.0), currentSnapshot.Duration);

        // Undo via Archive.SetAssetData replaces SNDI host -> coordinator refreshes snapshot back to 88200 (2.0s).
        archive.SetAssetData(sndiHost.AssetID, beforeEditSnapshot, archive.Game, archive.Platform);
        Assert.True(refreshCount > 0);
        var restoredWrapper = Assert.IsType<SoundInfoXboxWrapper>(currentSnapshot.SelectedObject);
        Assert.Equal(88200, restoredWrapper.dataSize);
        Assert.Equal(TimeSpan.FromSeconds(2.0), currentSnapshot.Duration);

        // Subsequent local edit toggles Flags -> must NOT overwrite restored dataSize back to stale 176400!
        restoredWrapper.Flags.FlagValueInt = 1;
        using (coordinator.SuppressNotifications())
        {
            Assert.True(SoundEditorCoordinator.TryApplySoundInfoEdit(archive, sound, restoredWrapper));
        }

        SoundInfoDisplaySnapshot finalSnapshot = SoundEditorCoordinator.BuildDisplaySnapshot(
            SoundEditorCoordinator.TryGetSndiHost(archive),
            sound);
        var finalWrapper = Assert.IsType<SoundInfoXboxWrapper>(finalSnapshot.SelectedObject);
        Assert.Equal(88200, finalWrapper.dataSize);
        Assert.Equal(1u, finalWrapper.Flags.FlagValueInt);
        Assert.Equal(TimeSpan.FromSeconds(2.0), finalSnapshot.Duration);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RoundTripUndoAndExternalEdit_GcnV1SoundInfo_ReloadsSnapshotDurationAndPreventsStaleOverwrite(bool useEvilHop)
    {
        var archive = CreateHeadlessArchive(GameVersion.BFBB, Platform.GameCube);
        var sound = new AssetSound("gcn_sfx", AssetType.Sound, GameVersion.BFBB, Platform.GameCube, new byte[4096]);
        AddLegacyHost(archive, sound);

        AssetHost sndiHost;
        if (useEvilHop)
        {
            sndiHost = archive.TableManager.GetSNDIHost(create: true);
            Assert.True(sndiHost.TryGetEvilHopAsset(out SoundInfoAsset evilSndi));
            evilSndi.Effects.Add(new SoundInfoAsset.DspHeader
            {
                SoundAssetId = new AssetId(sound.assetID),
                SampleCount = 32000,
                NibbleCount = 64000,
                SampleRate = 32000,
                IsLooped = false,
                Format = 0,
            });
        }
        else
        {
            var legacySndi = new AssetSNDI_GCN_V1("legacy_gcn1_sndi")
            {
                Entries_SND =
                [
                    new EntrySoundInfo_GCN_V1
                    {
                        Sound = sound.assetID,
                        num_samples = 32000,
                        num_adpcm_nibbles = 64000,
                        sample_rate = 32000,
                        Loop = false,
                        format = 0,
                    }
                ]
            };
            sndiHost = AddLegacyHost(archive, legacySndi);
        }

        SoundInfoDisplaySnapshot currentSnapshot = SoundEditorCoordinator.BuildDisplaySnapshot(sndiHost, sound);
        Assert.Equal(TimeSpan.FromSeconds(1.0), currentSnapshot.Duration);

        int refreshCount = 0;
        using var coordinator = new SoundTableSyncCoordinator(archive, () =>
        {
            refreshCount++;
            currentSnapshot = SoundEditorCoordinator.BuildDisplaySnapshot(
                SoundEditorCoordinator.TryGetSndiHost(archive),
                sound);
        });

        byte[] beforeEditSnapshot = sndiHost.ToAssetRecord().Data;

        // Local edit changes num_samples to 96000 (3.0s).
        var editedWrapper = Assert.IsType<SoundInfoGcn1Wrapper>(currentSnapshot.SelectedObject);
        editedWrapper.num_samples = 96000;
        using (coordinator.SuppressNotifications())
        {
            Assert.True(SoundEditorCoordinator.TryApplySoundInfoEdit(archive, sound, editedWrapper));
        }
        Assert.Equal(0, refreshCount);

        // Undo via Archive.SetAssetData restores 32000 samples (1.0s).
        archive.SetAssetData(sndiHost.AssetID, beforeEditSnapshot, archive.Game, archive.Platform);
        Assert.True(refreshCount > 0);
        var restoredWrapper = Assert.IsType<SoundInfoGcn1Wrapper>(currentSnapshot.SelectedObject);
        Assert.Equal(32000u, restoredWrapper.num_samples);
        Assert.Equal(TimeSpan.FromSeconds(1.0), currentSnapshot.Duration);

        // Subsequent edit toggles Loop -> must preserve undone num_samples = 32000!
        restoredWrapper.Loop = true;
        using (coordinator.SuppressNotifications())
        {
            Assert.True(SoundEditorCoordinator.TryApplySoundInfoEdit(archive, sound, restoredWrapper));
        }

        SoundInfoDisplaySnapshot finalSnapshot = SoundEditorCoordinator.BuildDisplaySnapshot(
            SoundEditorCoordinator.TryGetSndiHost(archive),
            sound);
        var finalWrapper = Assert.IsType<SoundInfoGcn1Wrapper>(finalSnapshot.SelectedObject);
        Assert.Equal(32000u, finalWrapper.num_samples);
        Assert.True(finalWrapper.Loop);
    }
}
