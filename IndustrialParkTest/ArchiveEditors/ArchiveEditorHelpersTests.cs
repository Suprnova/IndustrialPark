using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows.Forms;
using Xunit;
using IndustrialPark.ArchiveEditors.Other;

namespace IndustrialParkTest.ArchiveEditors;

public class ArchiveEditorHelpersTests
{
    [Theory]
    [InlineData("sd2.ini", 1)]
    [InlineData("sb.ini", 2)]
    [InlineData("sb04.ini", 3)]
    [InlineData("in.ini", 4)]
    [InlineData("in2.ini", 5)]
    [InlineData("rats.ini", 6)]
    public void GameConfigIniDetector_DetectsKnownGameInSameOrParentDirectory(string iniFileName, int expectedGameId)
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ip_ini_detect_" + Guid.NewGuid().ToString("N"));
        string levelDir = Path.Combine(tempRoot, "hb01");
        Directory.CreateDirectory(levelDir);

        try
        {
            string archivePath = Path.Combine(levelDir, "hb01.hip");
            Assert.Equal(0, GameConfigIniDetector.DetectGameFromIni(archivePath));

            // Place INI in parent directory
            string parentIni = Path.Combine(tempRoot, iniFileName);
            File.WriteAllText(parentIni, string.Empty);
            Assert.Equal(expectedGameId, GameConfigIniDetector.DetectGameFromIni(archivePath));

            // Move INI to same directory
            File.Delete(parentIni);
            string sameDirIni = Path.Combine(levelDir, iniFileName);
            File.WriteAllText(sameDirIni, string.Empty);
            Assert.Equal(expectedGameId, GameConfigIniDetector.DetectGameFromIni(archivePath));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void GameConfigIniDetector_NullOrEmptyPath_ReturnsUnknown()
    {
        Assert.Equal(0, GameConfigIniDetector.DetectGameFromIni(null));
        Assert.Equal(0, GameConfigIniDetector.DetectGameFromIni(string.Empty));
        Assert.Equal(0, GameConfigIniDetector.DetectGameFromIni("   "));
        Assert.Equal(0, GameConfigIniDetector.DetectGameFromDirectory(null));
    }

    [Fact]
    public void AssetIconPackLoader_InvertImage_InvertsRgbAndPreservesAlpha()
    {
        using var source = new Bitmap(2, 2, PixelFormat.Format32bppArgb);
        source.SetPixel(0, 0, Color.FromArgb(255, 10, 40, 200));
        source.SetPixel(1, 0, Color.FromArgb(128, 255, 0, 127));
        source.SetPixel(0, 1, Color.FromArgb(0, 50, 60, 70));
        source.SetPixel(1, 1, Color.FromArgb(255, 0, 0, 0));

        using Bitmap inverted = AssetIconPackLoader.InvertImage(source);

        Color p00 = inverted.GetPixel(0, 0);
        Assert.Equal(255, p00.A);
        Assert.Equal(245, p00.R);
        Assert.Equal(215, p00.G);
        Assert.Equal(55, p00.B);

        Color p11 = inverted.GetPixel(1, 1);
        Assert.Equal(255, p11.A);
        Assert.Equal(255, p11.R);
        Assert.Equal(255, p11.G);
        Assert.Equal(255, p11.B);

        Color p01 = inverted.GetPixel(0, 1);
        Assert.Equal(0, p01.A);
    }

    [Fact]
    public void AssetIconPackLoader_LoadFromDirectory_LoadsPngsAndConfigIni()
    {
        RunOnSta(() =>
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "ip_icons_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);

            try
            {
                using (var bmp = new Bitmap(20, 20, PixelFormat.Format32bppArgb))
                {
                    bmp.SetPixel(0, 0, Color.FromArgb(255, 20, 30, 40));
                    bmp.Save(Path.Combine(tempDir, "Default.png"), ImageFormat.Png);
                    bmp.Save(Path.Combine(tempDir, "CustomButton.png"), ImageFormat.Png);
                    bmp.Save(Path.Combine(tempDir, "BoxTrigger.png"), ImageFormat.Png);
                }

                File.WriteAllLines(Path.Combine(tempDir, "Config.ini"),
                [
                    "[Test Icon Pack]",
                    "# Comment line",
                    "Button = CustomButton",
                    "Trigger_Box = BoxTrigger",
                    "SimpleObject = MissingIcon",
                ]);

                using var loader = new AssetIconPackLoader();
                Assert.True(loader.LoadFromDirectory(tempDir, invertForDarkMode: true));
                Assert.Equal("Test Icon Pack", loader.IconPackTitle);
                Assert.NotNull(loader.ImageList);
                Assert.True(loader.ImageList.Images.ContainsKey("Default"));
                Assert.True(loader.ImageList.Images.ContainsKey("CustomButton"));
                Assert.Equal("CustomButton", loader.CustomImageKeys[AssetType.Button]);
                Assert.Equal("BoxTrigger", loader.SubtypeImageKeys[(AssetType.Trigger, "Box")]);
                Assert.False(loader.CustomImageKeys.ContainsKey(AssetType.SimpleObject));

                string resolvedSubtype = AssetIconPackLoader.ResolveImageKey(
                    AssetType.Trigger,
                    "Box",
                    loader.CustomImageKeys,
                    loader.SubtypeImageKeys,
                    loader.ImageList.Images.ContainsKey);
                Assert.Equal("BoxTrigger", resolvedSubtype);

                string resolvedFallback = AssetIconPackLoader.ResolveImageKey(
                    AssetType.SimpleObject,
                    null,
                    loader.CustomImageKeys,
                    loader.SubtypeImageKeys,
                    loader.ImageList.Images.ContainsKey);
                Assert.Equal("Default", resolvedFallback);
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        });
    }

    [Fact]
    public void AssetIconPackLoader_ResolveImageKey_BlocksCollidingCanonicalFallbacksAndPreservesNonColliding()
    {
        // All five colliding pairs: when only the colliding canonical name and "Default" exist,
        // ResolveImageKey must fall back to "Default" instead of picking the other kind's legacy icon.
        Assert.Equal("Default", AssetIconPackLoader.ResolveImageKey(
            AssetType.NPC, null, null, null, key => key is "NPC" or "Default"));

        Assert.Equal("Default", AssetIconPackLoader.ResolveImageKey(
            AssetType.Villain, null, null, null, key => key is "Villain" or "Default"));

        Assert.Equal("Default", AssetIconPackLoader.ResolveImageKey(
            DynamicKind.Flythrough, null, null, null, key => key is "Flythrough" or "Default"));

        Assert.Equal("Default", AssetIconPackLoader.ResolveImageKey(
            DynamicKind.Hangable, null, null, null, key => key is "Hangable" or "Default"));

        Assert.Equal("Default", AssetIconPackLoader.ResolveImageKey(
            DynamicKind.Turret, null, null, null, key => key is "Turret" or "Default"));

        // Legacy names still resolve to their true owners.
        Assert.Equal("NPC", AssetIconPackLoader.ResolveImageKey(
            AssetType.Villain, null, null, null, key => key is "NPC" or "Default"));

        Assert.Equal("Villain", AssetIconPackLoader.ResolveImageKey(
            AssetType.NPC, null, null, null, key => key is "Villain" or "Default"));

        // Non-colliding canonical fallbacks still work when the legacy name is absent.
        Assert.Equal("UI", AssetIconPackLoader.ResolveImageKey(
            AssetType.UI, null, null, null, key => key is "UI" or "Default"));

        Assert.Equal("SoundFX", AssetIconPackLoader.ResolveImageKey(
            AssetType.SoundFX, null, null, null, key => key is "SoundFX" or "Default"));

        Assert.Equal("Teleport", AssetIconPackLoader.ResolveImageKey(
            DynamicKind.Teleport, null, null, null, key => key is "Teleport" or "Default"));
    }

    [Fact]
    public void AssetIconPackLoader_CachesResolvedKeysCaseInsensitivelyAndInvalidatesOnReload()
    {
        using var loader = new AssetIconPackLoader();

        // Case-insensitive lookup via cached HashSet<string>
        loader.ConfigureHeadlessForTests(
            ["default", "trigger", "CustomTrig"],
            ["[Case Pack]", "Trigger_Box = CustomTrig"]);

        var boxTrig = AssetHost.FromEvilHop(
            new EvilHop.Assets.TriggerAsset { Id = new AssetId(1001), Name = "TRIG_BOX", Kind = EvilHop.Assets.TriggerAsset.Shape.Box },
            GameVersion.BFBB,
            Platform.GameCube);
        var sphereTrig = AssetHost.FromEvilHop(
            new EvilHop.Assets.TriggerAsset { Id = new AssetId(1002), Name = "TRIG_SPHERE", Kind = EvilHop.Assets.TriggerAsset.Shape.Sphere },
            GameVersion.BFBB,
            Platform.GameCube);
        var marker = AssetHost.FromEvilHop(
            new EvilHop.Assets.MarkerAsset { Id = new AssetId(1003), Name = "MRKR_1" },
            GameVersion.BFBB,
            Platform.GameCube);

        Assert.Equal("CustomTrig", loader.GetImageKey(boxTrig));
        Assert.Equal("Trigger", loader.GetImageKey(sphereTrig));
        Assert.Equal("Default", loader.GetImageKey(marker));

        // ApplyCustomImageKeys invalidates cached entries
        loader.ApplyCustomImageKeys(["Trigger_Sphere = CustomTrig"]);
        Assert.Equal("Trigger", loader.GetImageKey(boxTrig));
        Assert.Equal("CustomTrig", loader.GetImageKey(sphereTrig));

        // Verify memoization: counting lookup is only called on cache miss, not on repeated calls
        int lookupCalls = 0;
        loader.ConfigureHeadlessForTests(key =>
        {
            lookupCalls++;
            return string.Equals(key, "Default", StringComparison.OrdinalIgnoreCase);
        });

        Assert.Equal("Default", loader.GetImageKey(marker));
        int callsAfterFirstLookup = lookupCalls;
        Assert.True(callsAfterFirstLookup > 0);

        Assert.Equal("Default", loader.GetImageKey(marker));
        Assert.Equal("Default", loader.GetImageKey(marker));
        Assert.Equal(callsAfterFirstLookup, lookupCalls);

        // Reconfiguring invalidates memoized results
        loader.ConfigureHeadlessForTests(["Marker", "Default"]);
        Assert.Equal("Marker", loader.GetImageKey(marker));

        // Disposing clears cache and returns null
        loader.Dispose();
        Assert.Null(loader.GetImageKey(marker));
    }

    [Fact]
    public void AssetIconPackLoader_Reload_NotifiesSubscribersBeforeDisposingPreviousImageList()
    {
        RunOnSta(() =>
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "ip_icons_reload_" + Guid.NewGuid().ToString("N"));
            string firstDir = Path.Combine(tempRoot, "pack1");
            string secondDir = Path.Combine(tempRoot, "pack2");
            Directory.CreateDirectory(firstDir);
            Directory.CreateDirectory(secondDir);

            try
            {
                using (var bmp = new Bitmap(20, 20, PixelFormat.Format32bppArgb))
                {
                    bmp.SetPixel(0, 0, Color.FromArgb(255, 10, 20, 30));
                    bmp.Save(Path.Combine(firstDir, "Default.png"), ImageFormat.Png);
                    bmp.Save(Path.Combine(secondDir, "Default.png"), ImageFormat.Png);
                    bmp.Save(Path.Combine(secondDir, "Button.png"), ImageFormat.Png);
                }

                using var loader = new AssetIconPackLoader();
                Assert.True(loader.LoadFromDirectory(firstDir, invertForDarkMode: false));

                ImageList firstImageList = loader.ImageList;
                Assert.NotNull(firstImageList);
                Assert.NotEqual(IntPtr.Zero, firstImageList.Handle);
                Assert.True(firstImageList.HandleCreated);
                Assert.True(firstImageList.Images.ContainsKey("Default"));

                using var listView = new ListView { SmallImageList = firstImageList };
                int notificationCount = 0;
                bool handleAliveDuringCallback = false;
                ImageList notifiedImageList = null;

                Action<ImageList> handler = updated =>
                {
                    notificationCount++;
                    notifiedImageList = updated;
                    handleAliveDuringCallback = firstImageList.HandleCreated;
                    Assert.Same(loader.ImageList, updated);
                    Assert.NotSame(firstImageList, updated);
                    listView.SmallImageList = updated;
                };

                loader.ImageListChanged += handler;
                try
                {
                    Assert.True(loader.LoadFromDirectory(secondDir, invertForDarkMode: false));
                }
                finally
                {
                    loader.ImageListChanged -= handler;
                }

                Assert.Equal(1, notificationCount);
                Assert.True(handleAliveDuringCallback);
                Assert.NotNull(notifiedImageList);
                Assert.True(notifiedImageList.Images.ContainsKey("Default"));
                Assert.True(notifiedImageList.Images.ContainsKey("Button"));
                Assert.Same(notifiedImageList, listView.SmallImageList);
                Assert.False(firstImageList.HandleCreated);
            }
            finally
            {
                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, recursive: true);
            }
        });
    }

    [Fact]
    public void AssetIconPackLoader_ReloadFailure_PreservesActiveImageListAndDoesNotNotify()
    {
        RunOnSta(() =>
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "ip_icons_fail_" + Guid.NewGuid().ToString("N"));
            string validDir = Path.Combine(tempRoot, "valid");
            string corruptDir = Path.Combine(tempRoot, "corrupt");
            Directory.CreateDirectory(validDir);
            Directory.CreateDirectory(corruptDir);

            try
            {
                using (var bmp = new Bitmap(20, 20, PixelFormat.Format32bppArgb))
                {
                    bmp.SetPixel(0, 0, Color.FromArgb(255, 10, 20, 30));
                    bmp.Save(Path.Combine(validDir, "Default.png"), ImageFormat.Png);
                }

                File.WriteAllBytes(Path.Combine(corruptDir, "Broken.png"), [0x01, 0x02, 0x03, 0x04]);

                using var loader = new AssetIconPackLoader();
                Assert.True(loader.LoadFromDirectory(validDir, invertForDarkMode: false));
                ImageList activeImageList = loader.ImageList;
                Assert.NotNull(activeImageList);
                Assert.NotEqual(IntPtr.Zero, activeImageList.Handle);
                Assert.True(activeImageList.HandleCreated);

                int notificationCount = 0;
                loader.ImageListChanged += _ => notificationCount++;

                Assert.ThrowsAny<Exception>(() => loader.LoadFromDirectory(corruptDir, invertForDarkMode: false));

                Assert.Equal(0, notificationCount);
                Assert.Same(activeImageList, loader.ImageList);
                Assert.True(activeImageList.HandleCreated);
                Assert.True(activeImageList.Images.ContainsKey("Default"));
            }
            finally
            {
                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, recursive: true);
            }
        });
    }

    [Fact]
    public void AssetIconPackLoader_Dispose_NotifiesNullBeforeDisposingActiveImageList()
    {
        RunOnSta(() =>
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "ip_icons_dispose_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);

            try
            {
                using (var bmp = new Bitmap(20, 20, PixelFormat.Format32bppArgb))
                {
                    bmp.SetPixel(0, 0, Color.FromArgb(255, 10, 20, 30));
                    bmp.Save(Path.Combine(tempDir, "Default.png"), ImageFormat.Png);
                }

                var loader = new AssetIconPackLoader();
                Assert.True(loader.LoadFromDirectory(tempDir, invertForDarkMode: false));
                ImageList activeImageList = loader.ImageList;
                Assert.NotNull(activeImageList);
                Assert.NotEqual(IntPtr.Zero, activeImageList.Handle);
                Assert.True(activeImageList.HandleCreated);

                int notificationCount = 0;
                bool handleAliveDuringCallback = false;
                ImageList notified = activeImageList;

                loader.ImageListChanged += updated =>
                {
                    notificationCount++;
                    notified = updated;
                    handleAliveDuringCallback = activeImageList.HandleCreated;
                    Assert.Null(loader.ImageList);
                };

                loader.Dispose();

                Assert.Equal(1, notificationCount);
                Assert.Null(notified);
                Assert.True(handleAliveDuringCallback);
                Assert.False(activeImageList.HandleCreated);

                // Second Dispose should not emit a redundant notification.
                loader.Dispose();
                Assert.Equal(1, notificationCount);
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        });
    }

    [Fact]
    public void ArchiveRefreshCoordinator_CoalescesMultipleRequestsAndBatchesAssetMutations()
    {
        Action scheduledAction = null;
        int scheduleCount = 0;
        var flushed = new List<(ArchiveRefreshKind Kind, IReadOnlyList<uint> Added, IReadOnlyList<uint> Removed)>();

        var coordinator = new ArchiveRefreshCoordinator(
            action =>
            {
                scheduleCount++;
                scheduledAction = action;
            },
            () => true,
            (kind, added, removed) => flushed.Add((kind, added, removed)));

        Assert.False(coordinator.RequestRefresh(ArchiveRefreshKind.None));
        Assert.Equal(0, scheduleCount);

        coordinator.RecordAssetMutation(100u, true);
        coordinator.RecordAssetMutation(100u, true); // duplicate deduplicated
        coordinator.RecordAssetMutation(200u, false);
        coordinator.RecordAssetMutation(null, true); // ignored

        Assert.True(coordinator.RequestRefresh(ArchiveRefreshKind.AssetMutations));
        Assert.False(coordinator.RequestRefresh(ArchiveRefreshKind.LayerList | ArchiveRefreshKind.Menus));
        Assert.Equal(1, scheduleCount);
        Assert.True(coordinator.IsRefreshPending);

        scheduledAction();

        Assert.False(coordinator.IsRefreshPending);
        Assert.Equal(ArchiveRefreshKind.None, coordinator.PendingRefresh);
        Assert.Single(flushed);
        Assert.Equal(ArchiveRefreshKind.AssetMutations | ArchiveRefreshKind.LayerList | ArchiveRefreshKind.Menus, flushed[0].Kind);
        Assert.Equal([100u], flushed[0].Added);
        Assert.Equal([200u], flushed[0].Removed);
    }

    [Fact]
    public void ArchiveRefreshCoordinator_RespectsCanScheduleAndConsumesOneShotState()
    {
        bool canSchedule = false;
        int scheduleCount = 0;

        var coordinator = new ArchiveRefreshCoordinator(
            _ => scheduleCount++,
            () => canSchedule,
            (_, _, _) => { });

        Assert.False(coordinator.RequestRefresh(ArchiveRefreshKind.Layout));
        Assert.Equal(0, scheduleCount);
        Assert.Equal(ArchiveRefreshKind.Layout, coordinator.PendingRefresh);

        coordinator.RequestedLayerIndex = 3;
        Assert.Equal(3, coordinator.ConsumeRequestedLayerIndex(fallbackLayerIndex: 0));
        Assert.Equal(0, coordinator.ConsumeRequestedLayerIndex(fallbackLayerIndex: 0));

        coordinator.SkipNextSelectionRefresh = true;
        Assert.True(coordinator.ConsumeSkipNextSelectionRefresh());
        Assert.False(coordinator.ConsumeSkipNextSelectionRefresh());
    }

    [Fact]
    public void ArchiveRefreshCoordinator_CoalescesAutocompleteMutationsAndFlushesInSinglePass()
    {
        Action scheduledAction = null;
        int scheduleCount = 0;
        var flushed = new List<(
            ArchiveRefreshKind Kind,
            IReadOnlyList<uint> AddedIds,
            IReadOnlyList<uint> RemovedIds,
            IReadOnlyList<string> AddedNames,
            IReadOnlyList<string> RemovedNames)>();

        var coordinator = new ArchiveRefreshCoordinator(
            action =>
            {
                scheduleCount++;
                scheduledAction = action;
            },
            () => true,
            (kind, addedIds, removedIds, addedNames, removedNames) =>
                flushed.Add((kind, addedIds, removedIds, addedNames, removedNames)));

        // Net +1 for "ASSET_A" (+2, -1)
        coordinator.RecordAssetMutation(1u, true, "ASSET_A");
        coordinator.RecordAssetMutation(2u, true, "ASSET_A");
        coordinator.RecordAssetMutation(1u, false, "ASSET_A");

        // Net 0 for "ASSET_B" (+1, -1) -> cancels out completely
        coordinator.RecordAssetMutation(3u, true, "ASSET_B");
        coordinator.RecordAssetMutation(3u, false, "ASSET_B");

        // Net -1 for "ASSET_C"
        coordinator.RecordAssetMutation(4u, false, "ASSET_C");

        // Null/empty names ignored
        coordinator.RecordAutocompleteMutation(null, true);
        coordinator.RecordAutocompleteMutation(string.Empty, false);

        Assert.True(coordinator.RequestRefresh(ArchiveRefreshKind.AssetMutations | ArchiveRefreshKind.Autocomplete));
        Assert.False(coordinator.RequestRefresh(ArchiveRefreshKind.Autocomplete | ArchiveRefreshKind.Menus));
        Assert.Equal(1, scheduleCount);

        scheduledAction();

        Assert.Single(flushed);
        Assert.Equal(
            ArchiveRefreshKind.AssetMutations | ArchiveRefreshKind.Autocomplete | ArchiveRefreshKind.Menus,
            flushed[0].Kind);
        Assert.Equal(["ASSET_A"], flushed[0].AddedNames);
        Assert.Equal(["ASSET_C"], flushed[0].RemovedNames);
    }

    [Fact]
    public void ArchiveRefreshCoordinator_ClearPending_ResetsFlagsAssetIdsAndAutocompleteDeltas()
    {
        Action scheduledAction = null;
        var flushed = new List<(
            ArchiveRefreshKind Kind,
            IReadOnlyList<uint> AddedIds,
            IReadOnlyList<uint> RemovedIds,
            IReadOnlyList<string> AddedNames,
            IReadOnlyList<string> RemovedNames)>();

        var coordinator = new ArchiveRefreshCoordinator(
            action => scheduledAction = action,
            () => true,
            (kind, addedIds, removedIds, addedNames, removedNames) =>
                flushed.Add((kind, addedIds, removedIds, addedNames, removedNames)));

        coordinator.RecordAssetMutation(10u, true, "STALE_ASSET");
        coordinator.RequestedLayerIndex = 2;
        coordinator.SkipNextSelectionRefresh = true;
        Assert.True(coordinator.RequestRefresh(ArchiveRefreshKind.AssetMutations | ArchiveRefreshKind.Autocomplete));

        coordinator.ClearPending();

        Assert.False(coordinator.IsRefreshPending);
        Assert.Equal(ArchiveRefreshKind.None, coordinator.PendingRefresh);
        Assert.Equal(0, coordinator.ConsumeRequestedLayerIndex(0));
        Assert.False(coordinator.ConsumeSkipNextSelectionRefresh());

        // If a previously queued callback fires after ClearPending, it flushes empty state
        scheduledAction();
        Assert.Single(flushed);
        Assert.Equal(ArchiveRefreshKind.None, flushed[0].Kind);
        Assert.Empty(flushed[0].AddedIds);
        Assert.Empty(flushed[0].RemovedIds);
        Assert.Empty(flushed[0].AddedNames);
        Assert.Empty(flushed[0].RemovedNames);
    }

    [Fact]
    public void ArchiveRefreshCoordinator_RecordMutationsFromWorkerThreads_IsThreadSafe()
    {
        Action scheduledAction = null;
        IReadOnlyList<string> flushedAddedNames = null;

        var coordinator = new ArchiveRefreshCoordinator(
            action => scheduledAction = action,
            () => true,
            (_, _, _, addedNames, _) => flushedAddedNames = addedNames);

        const int workerCount = 4;
        const int perWorker = 50;
        var threads = new Thread[workerCount];
        for (int w = 0; w < workerCount; w++)
        {
            int workerIndex = w;
            threads[w] = new Thread(() =>
            {
                for (int i = 0; i < perWorker; i++)
                {
                    uint id = (uint)(workerIndex * 1000 + i + 1);
                    coordinator.RecordAssetMutation(id, true, $"ASSET_{id}");
                }
            });
            threads[w].Start();
        }

        foreach (var t in threads)
            t.Join();

        Assert.True(coordinator.RequestRefresh(ArchiveRefreshKind.AssetMutations | ArchiveRefreshKind.Autocomplete));
        scheduledAction();

        Assert.NotNull(flushedAddedNames);
        Assert.Equal(workerCount * perWorker, flushedAddedNames.Count);
    }

    [Fact]
    public void ArchiveEditorDockingController_DockAndUndock_RestoresParentBoundsAndOrder()
    {
        RunOnSta(() =>
        {
            using var originPanel = new Panel { Size = new Size(400, 400) };
            using var destinationPanel = new Panel { Size = new Size(300, 500) };
            using var assetTypes = new ComboBox { Bounds = new Rectangle(10, 10, 120, 24), Anchor = AnchorStyles.Top | AnchorStyles.Left, Margin = new Padding(3) };
            using var findAsset = new TextBox { Bounds = new Rectangle(10, 40, 120, 24), Anchor = AnchorStyles.Top | AnchorStyles.Right, Margin = new Padding(4) };
            using var assetList = new ListView { Bounds = new Rectangle(10, 70, 200, 200), Dock = DockStyle.None, Anchor = AnchorStyles.Top | AnchorStyles.Bottom, Margin = new Padding(5) };

            originPanel.Controls.Add(assetTypes);
            originPanel.Controls.Add(findAsset);
            originPanel.Controls.Add(assetList);

            int idxTypes = originPanel.Controls.GetChildIndex(assetTypes);
            int idxFind = originPanel.Controls.GetChildIndex(findAsset);
            int idxList = originPanel.Controls.GetChildIndex(assetList);

            using var controller = new ArchiveEditorDockingController();
            Assert.False(controller.IsDocked);
            Assert.False(controller.UndockControls(destinationPanel, assetTypes, findAsset, assetList));

            Assert.True(controller.DockControls(destinationPanel, assetTypes, findAsset, assetList));
            Assert.True(controller.IsDocked);
            Assert.False(controller.DockControls(destinationPanel, assetTypes, findAsset, assetList));

            Assert.Same(destinationPanel, controller.Container.Parent);
            Assert.Same(controller.Container, assetTypes.Parent);
            Assert.Same(controller.Container, findAsset.Parent);
            Assert.Same(controller.Container, assetList.Parent);
            Assert.Equal(DockStyle.Fill, assetTypes.Dock);
            Assert.Equal(DockStyle.Fill, findAsset.Dock);
            Assert.Equal(DockStyle.Fill, assetList.Dock);
            Assert.Equal(new Padding(0), assetTypes.Margin);

            Assert.True(controller.UndockControls(destinationPanel, assetTypes, findAsset, assetList));
            Assert.False(controller.IsDocked);
            Assert.Null(controller.Container.Parent);

            Assert.Same(originPanel, assetTypes.Parent);
            Assert.Same(originPanel, findAsset.Parent);
            Assert.Same(originPanel, assetList.Parent);
            Assert.Equal(new Padding(3), assetTypes.Margin);
            Assert.Equal(new Padding(4), findAsset.Margin);
            Assert.Equal(new Padding(5), assetList.Margin);
            Assert.Equal(AnchorStyles.Top | AnchorStyles.Left, assetTypes.Anchor);
            Assert.Equal(AnchorStyles.Top | AnchorStyles.Right, findAsset.Anchor);
            Assert.Equal(AnchorStyles.Top | AnchorStyles.Bottom, assetList.Anchor);
            Assert.Equal(idxTypes, originPanel.Controls.GetChildIndex(assetTypes));
            Assert.Equal(idxFind, originPanel.Controls.GetChildIndex(findAsset));
            Assert.Equal(idxList, originPanel.Controls.GetChildIndex(assetList));
        });
    }

    [Fact]
    public void ArchiveEditorDockingController_SynchronizesEnabledStateAcrossDockAndUndock()
    {
        RunOnSta(() =>
        {
            using var originPanel = new Panel { Size = new Size(400, 400), Enabled = false };
            using var destinationPanel = new Panel { Size = new Size(300, 500), Enabled = true };
            using var assetTypes = new ComboBox();
            using var findAsset = new TextBox();
            using var assetList = new ListView();

            originPanel.Controls.Add(assetTypes);
            originPanel.Controls.Add(findAsset);
            originPanel.Controls.Add(assetList);

            using var controller = new ArchiveEditorDockingController();
            controller.SetEnabled(false);

            Assert.True(controller.DockControls(destinationPanel, assetTypes, findAsset, assetList));
            Assert.False(controller.IsContainerEnabled);
            Assert.False(controller.Container.Enabled);
            Assert.False(assetTypes.Enabled);
            Assert.False(findAsset.Enabled);
            Assert.False(assetList.Enabled);

            controller.SetEnabled(true);
            Assert.True(controller.IsContainerEnabled);
            Assert.True(controller.Container.Enabled);
            Assert.True(assetList.Enabled);

            // Undocking during teardown with isEnabled: false keeps container and controls disabled.
            Assert.True(controller.UndockControls(destinationPanel, assetTypes, findAsset, assetList, isEnabled: false));
            Assert.False(controller.IsDocked);
            Assert.False(controller.IsContainerEnabled);
            Assert.False(controller.Container.Enabled);
            Assert.False(assetTypes.Enabled);
            Assert.False(findAsset.Enabled);
            Assert.False(assetList.Enabled);
        });
    }

    [Theory]
    [InlineData(true, false, true, true, true, false)]
    [InlineData(false, true, true, true, true, false)]
    [InlineData(false, false, false, true, true, false)]
    [InlineData(false, false, true, false, true, false)]
    [InlineData(false, false, true, true, false, false)]
    [InlineData(false, false, true, true, true, true)]
    public void ArchiveEditorDockingController_CanDockControls_RequiresLiveControllerContainerDestinationAndChildren(
        bool controllerDisposed,
        bool isDocked,
        bool containerLive,
        bool destinationLive,
        bool allChildrenLive,
        bool expected)
    {
        Assert.Equal(
            expected,
            ArchiveEditorDockingController.CanDockControls(
                controllerDisposed,
                isDocked,
                containerLive,
                destinationLive,
                allChildrenLive));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public void ArchiveEditorDockingController_TeardownDecisionHelpers_RequireBothEndpointsLive(
        bool firstLive,
        bool secondLive,
        bool expected)
    {
        Assert.Equal(expected, ArchiveEditorDockingController.CanDetachChildFromContainer(firstLive, secondLive));
        Assert.Equal(expected, ArchiveEditorDockingController.CanDetachContainerFromOrigin(firstLive, secondLive));
        Assert.Equal(expected, ArchiveEditorDockingController.CanRestoreChildToSavedParent(firstLive, secondLive));
    }

    [Fact]
    public void ArchiveEditorDockingController_DockControls_ReturnsFalseWhenControllerDestinationOrChildIsDisposed()
    {
        RunOnSta(() =>
        {
            using var destinationPanel = new Panel();
            using var assetTypes = new ComboBox();
            using var findAsset = new TextBox();
            using var assetList = new ListView();

            // Disposed controller returns false.
            var disposedController = new ArchiveEditorDockingController();
            disposedController.Dispose();
            Assert.False(disposedController.DockControls(destinationPanel, assetTypes, findAsset, assetList));
            Assert.False(disposedController.IsDocked);

            // Disposed destination returns false.
            using var controller = new ArchiveEditorDockingController();
            var disposedDestination = new Panel();
            disposedDestination.Dispose();
            Assert.False(controller.DockControls(disposedDestination, assetTypes, findAsset, assetList));
            Assert.False(controller.IsDocked);
            Assert.Equal(0, controller.OriginalLayoutCount);

            // Disposed child control returns false without mutating destination.
            var disposedChild = new TextBox();
            disposedChild.Dispose();
            Assert.False(controller.DockControls(destinationPanel, assetTypes, disposedChild, assetList));
            Assert.False(controller.IsDocked);
            Assert.Empty(destinationPanel.Controls);
            Assert.Equal(0, controller.OriginalLayoutCount);
        });
    }

    [Fact]
    public void ArchiveEditorDockingController_UndockControls_HandlesDisposedOriginSavedParentChildAndControllerSafely()
    {
        RunOnSta(() =>
        {
            // Case 1: Saved parent and one child are disposed before undock; live controls detach and state resets.
            var originPanel = new Panel { Size = new Size(400, 400) };
            using var destinationPanel = new Panel { Size = new Size(300, 500) };
            using var assetTypes = new ComboBox();
            var findAsset = new TextBox();
            using var assetList = new ListView();

            originPanel.Controls.Add(assetTypes);
            originPanel.Controls.Add(findAsset);
            originPanel.Controls.Add(assetList);

            using var controller = new ArchiveEditorDockingController();
            Assert.True(controller.DockControls(destinationPanel, assetTypes, findAsset, assetList));
            Assert.Equal(3, controller.OriginalLayoutCount);

            originPanel.Dispose();
            findAsset.Dispose();

            Assert.True(controller.UndockControls(destinationPanel, assetTypes, findAsset, assetList));
            Assert.False(controller.IsDocked);
            Assert.Equal(0, controller.OriginalLayoutCount);
            Assert.Null(controller.Container.Parent);
            Assert.Null(assetTypes.Parent);
            Assert.Null(assetList.Parent);

            // Case 2: Controller and origin are disposed before undock; teardown still clears layouts and resets IsDocked.
            using var originPanel2 = new Panel();
            var destinationPanel2 = new Panel();
            using var assetTypes2 = new ComboBox();
            using var findAsset2 = new TextBox();
            using var assetList2 = new ListView();
            originPanel2.Controls.Add(assetTypes2);
            originPanel2.Controls.Add(findAsset2);
            originPanel2.Controls.Add(assetList2);

            var controller2 = new ArchiveEditorDockingController();
            Assert.True(controller2.DockControls(destinationPanel2, assetTypes2, findAsset2, assetList2));
            controller2.Dispose();
            destinationPanel2.Dispose();

            Assert.True(controller2.UndockControls(destinationPanel2, assetTypes2, findAsset2, assetList2));
            Assert.False(controller2.IsDocked);
            Assert.Equal(0, controller2.OriginalLayoutCount);
        });
    }

    [Fact]
    public void AssetHostSearchAndDiffHelper_TryParseSearchAssetId_MatchesLegacyParityAndThrowsNoExceptionsOnHex()
    {
        string[] hexCases =
        [
            "0x",
            "0X",
            "0x0",
            "0x1",
            "0x1234abcd",
            "0XDEADBEEF",
            "0xFFFFFFFF",
            "0x000000000001",
            "0xFFFFFFFFF",
            "0x1G",
            "0x 1",
            "0x1 ",
            "0x\t1",
            "0x1\n",
            "0x+1",
            "0x-1",
            "0x0x1",
        ];

        foreach (string query in hexCases)
        {
            bool expectedOk;
            uint expectedId = 0;
            try
            {
                expectedId = HexUIntTypeConverter.AssetIDFromString(query);
                expectedOk = true;
            }
            catch
            {
                expectedOk = false;
            }

            bool actualOk = AssetHostSearchAndDiffHelper.TryParseSearchAssetId(query, null, out uint actualId);
            Assert.Equal(expectedOk, actualOk);
            Assert.Equal(expectedId, actualId);
        }

        // Null query returns false without throwing.
        Assert.False(AssetHostSearchAndDiffHelper.TryParseSearchAssetId(null, null, out uint nullId));
        Assert.Equal(0u, nullId);

        // Plain-text BKDRHash fallback matches HexUIntTypeConverter.AssetIDFromString.
        const string plainText = "SPAWN_MARKER_01";
        uint expectedPlainId = HexUIntTypeConverter.AssetIDFromString(plainText);
        Assert.True(AssetHostSearchAndDiffHelper.TryParseSearchAssetId(plainText, null, out uint actualPlainId));
        Assert.Equal(expectedPlainId, actualPlainId);

        // JSON clipboard array fallback matches HexUIntTypeConverter.AssetIDFromString.
        const string clipboardJson = "[{\"AHDR\":{\"assetID\":305419896}}]";
        uint expectedClipboardId = HexUIntTypeConverter.AssetIDFromString(clipboardJson);
        Assert.Equal(0x12345678u, expectedClipboardId);
        Assert.True(AssetHostSearchAndDiffHelper.TryParseSearchAssetId(clipboardJson, null, out uint actualClipboardId));
        Assert.Equal(expectedClipboardId, actualClipboardId);

        // Custom parseAssetId delegate is preserved (both success and exception paths).
        Assert.True(AssetHostSearchAndDiffHelper.TryParseSearchAssetId("0x", _ => 0xCAFEBABEu, out uint customId));
        Assert.Equal(0xCAFEBABEu, customId);
        Assert.False(AssetHostSearchAndDiffHelper.TryParseSearchAssetId("0x1234", _ => throw new FormatException("custom"), out uint failedCustomId));
        Assert.Equal(0u, failedCustomId);

        // Verify zero FirstChanceExceptions are thrown on partial/invalid 0x prefixes on this thread.
        int currentThreadId = Environment.CurrentManagedThreadId;
        int exceptionsOnThread = 0;
        EventHandler<FirstChanceExceptionEventArgs> handler = (_, _) =>
        {
            if (Environment.CurrentManagedThreadId == currentThreadId)
                Interlocked.Increment(ref exceptionsOnThread);
        };

        AppDomain.CurrentDomain.FirstChanceException += handler;
        try
        {
            string[] invalidHexPrefixes = ["0x", "0X", "0x1G", "0xFFFFFFFFF", "0x 1", "0x1 ", "0x\t1", "0x1\n", "0x+1", "0x-1"];
            foreach (string invalid in invalidHexPrefixes)
            {
                Assert.False(AssetHostSearchAndDiffHelper.TryParseSearchAssetId(invalid, null, out uint parsed));
                Assert.Equal(0u, parsed);
            }
        }
        finally
        {
            AppDomain.CurrentDomain.FirstChanceException -= handler;
        }

        Assert.Equal(0, exceptionsOnThread);
    }

    [Fact]
    public void AssetHostSearchAndDiffHelper_FilterHosts_ParityEdgeCasesAndOverflowFallback()
    {
        AssetHost hostA = CreateSyntheticSearchHost(0x10000001u, "PLAYER_SPAWN", AssetType.Marker);
        AssetHost hostB = CreateSyntheticSearchHost(0x10000002u, "BOX_01", AssetType.Trigger);
        AssetHost hostC = CreateSyntheticSearchHost(0x12345678u, "CAMERA_MAIN", AssetType.Camera);
        AssetHost hostHash = CreateSyntheticSearchHost(new AssetID("SECRET_HASH_QUERY"), "UNRELATED_NAME", AssetType.Counter);
        AssetHost[] hosts = [hostA, hostB, hostC, hostHash];
        var byId = new Dictionary<uint, AssetHost>
        {
            [hostA.AssetID] = hostA,
            [hostB.AssetID] = hostB,
            [hostC.AssetID] = hostC,
            [hostHash.AssetID] = hostHash,
        };

        // Name match
        AssetHostSearchResult byName = AssetHostSearchAndDiffHelper.FilterHosts(
            "spawn", hosts, byId.ContainsKey, id => byId[id], t => t.ToString());
        Assert.False(byName.IsEmptyQuery);
        Assert.False(byName.HasInvalidAssetId);
        Assert.Single(byName.Hosts);
        Assert.Same(hostA, byName.Hosts[0]);

        // Type display-name match
        AssetHostSearchResult byType = AssetHostSearchAndDiffHelper.FilterHosts(
            "trigger", hosts, byId.ContainsKey, id => byId[id], t => t.ToString());
        Assert.False(byType.HasInvalidAssetId);
        Assert.Single(byType.Hosts);
        Assert.Same(hostB, byType.Hosts[0]);

        // Valid 0x hex ID match
        AssetHostSearchResult byHex = AssetHostSearchAndDiffHelper.FilterHosts(
            "0x12345678", hosts, byId.ContainsKey, id => byId[id], t => t.ToString());
        Assert.False(byHex.HasInvalidAssetId);
        Assert.Equal(0x12345678u, byHex.ParsedAssetId);
        Assert.Single(byHex.Hosts);
        Assert.Same(hostC, byHex.Hosts[0]);

        // Invalid / whitespace-padded 0x prefix sets HasInvalidAssetId while preserving name/type matches
        foreach (string invalidHex in new[] { "0x", "0x1G", "0xFFFFFFFFF", "0x 12345678", "0x12345678 " })
        {
            AssetHostSearchResult invalidRes = AssetHostSearchAndDiffHelper.FilterHosts(
                invalidHex, hosts, byId.ContainsKey, id => byId[id], t => t.ToString());
            Assert.True(invalidRes.HasInvalidAssetId, $"Expected HasInvalidAssetId=true for '{invalidHex}'");
            Assert.Equal(0u, invalidRes.ParsedAssetId);
        }

        // JSON clipboard array query
        AssetHostSearchResult byClipboard = AssetHostSearchAndDiffHelper.FilterHosts(
            "[{\"AHDR\":{\"assetID\":305419896}}]", hosts, byId.ContainsKey, id => byId[id], t => t.ToString());
        Assert.False(byClipboard.HasInvalidAssetId);
        Assert.Equal(0x12345678u, byClipboard.ParsedAssetId);
        Assert.Single(byClipboard.Hosts);
        Assert.Same(hostC, byClipboard.Hosts[0]);

        // Plain-text BKDRHash query
        AssetHostSearchResult byPlainHash = AssetHostSearchAndDiffHelper.FilterHosts(
            "SECRET_HASH_QUERY", hosts, byId.ContainsKey, id => byId[id], t => t.ToString());
        Assert.False(byPlainHash.HasInvalidAssetId);
        Assert.Equal((uint)new AssetID("SECRET_HASH_QUERY"), byPlainHash.ParsedAssetId);
        Assert.Single(byPlainHash.Hosts);
        Assert.Same(hostHash, byPlainHash.Hosts[0]);

        // Null getTypeDisplayName is handled cleanly (name and ID matches still work)
        AssetHostSearchResult nullDisplayName = AssetHostSearchAndDiffHelper.FilterHosts(
            "spawn", hosts, byId.ContainsKey, id => byId[id], getTypeDisplayName: null);
        Assert.Single(nullDisplayName.Hosts);
        Assert.Same(hostA, nullDisplayName.Hosts[0]);

        // Custom parseAssetId delegate is preserved
        AssetHostSearchResult customParser = AssetHostSearchAndDiffHelper.FilterHosts(
            "0x", hosts, byId.ContainsKey, id => byId[id], t => t.ToString(), _ => hostC.AssetID);
        Assert.False(customParser.HasInvalidAssetId);
        Assert.Equal(hostC.AssetID, customParser.ParsedAssetId);
        Assert.Single(customParser.Hosts);
        Assert.Same(hostC, customParser.Hosts[0]);

        // >256 distinct out-of-range AssetType values exercise the overflow dictionary fallback cleanly
        var overflowHosts = new List<AssetHost>(600);
        for (int i = 0; i < 300; i++)
        {
            var customType = (AssetType)(0x7F000000u + (uint)i);
            overflowHosts.Add(CreateSyntheticSearchHost((uint)(i * 2 + 1), $"ASSET_{i}_A", customType));
            overflowHosts.Add(CreateSyntheticSearchHost((uint)(i * 2 + 2), $"ASSET_{i}_B", customType));
        }

        int overflowCalls = 0;
        AssetHostSearchResult overflowResult = AssetHostSearchAndDiffHelper.FilterHosts(
            "CUSTOM_MATCH_299",
            overflowHosts,
            _ => false,
            _ => null,
            t =>
            {
                overflowCalls++;
                return (uint)t == 0x7F000000u + 299u ? "CUSTOM_MATCH_299" : "OTHER";
            });
        Assert.Equal(300, overflowCalls);
        Assert.Equal(2, overflowResult.Hosts.Count);
    }

    [Fact]
    public void AssetHostSearchAndDiffHelper_FilterHosts_CachesTypeDisplayNameAtMostOncePerDistinctAssetType()
    {
        AssetType[] distinctTypes =
        [
            AssetType.SimpleObject, AssetType.Platform, AssetType.Trigger, AssetType.Marker, AssetType.Counter,
            AssetType.Timer, AssetType.Dispatcher, AssetType.Group, AssetType.Camera, AssetType.Light,
            AssetType.Button, AssetType.Boulder, AssetType.Pickup, AssetType.Player, AssetType.Portal,
            AssetType.Script, AssetType.Surface, AssetType.Texture, AssetType.Model, AssetType.Sound
        ];

        const int hostCount = 5000;
        var hosts = new AssetHost[hostCount];
        var byId = new Dictionary<uint, AssetHost>(hostCount);
        for (int i = 0; i < hostCount; i++)
        {
            AssetType type = distinctTypes[i % distinctTypes.Length];
            uint id = (uint)(0x20000000 + i);
            var host = CreateSyntheticSearchHost(id, $"LEVEL_ASSET_{i:D4}", type);
            hosts[i] = host;
            byId[id] = host;
        }

        int displayNameCalls = 0;
        AssetHostSearchResult result = AssetHostSearchAndDiffHelper.FilterHosts(
            "Trigger",
            hosts,
            byId.ContainsKey,
            id => byId[id],
            t =>
            {
                displayNameCalls++;
                return ArchiveEditor.GetAssetTypeDisplayName(t);
            });

        Assert.Equal(hostCount / distinctTypes.Length, result.Hosts.Count);
        Assert.Equal(distinctTypes.Length, displayNameCalls);
    }

    [Fact]
    [Trait("Category", "Benchmark")]
    public void AssetHostSearchAndDiffHelper_Microbenchmark_SearchAndInvalidHexParsing()
    {
        AssetType[] distinctTypes =
        [
            AssetType.SimpleObject, AssetType.Platform, AssetType.Trigger, AssetType.Marker, AssetType.Counter,
            AssetType.Timer, AssetType.Dispatcher, AssetType.Group, AssetType.Camera, AssetType.Light,
            AssetType.Button, AssetType.Boulder, AssetType.Pickup, AssetType.Player, AssetType.Portal,
            AssetType.Script, AssetType.Surface, AssetType.Texture, AssetType.Model, AssetType.Sound
        ];

        const int hostCount = 5000;
        var hosts = new AssetHost[hostCount];
        var byId = new Dictionary<uint, AssetHost>(hostCount);
        for (int i = 0; i < hostCount; i++)
        {
            AssetType type = distinctTypes[i % distinctTypes.Length];
            uint id = (uint)(0x30000000 + i);
            var host = CreateSyntheticSearchHost(id, $"HB01_OBJECT_{i:D4}", type);
            hosts[i] = host;
            byId[id] = host;
        }

        string[] invalidHexQueries = ["0x", "0x1G", "0xFFFFFFFFF", "0x 1", "0x1 "];

        // Warmup
        for (int i = 0; i < 10; i++)
        {
            AssetHostSearchAndDiffHelper.FilterHosts("nomatch_xyz", hosts, byId.ContainsKey, id => byId[id], ArchiveEditor.GetAssetTypeDisplayName);
            AssetHostSearchAndDiffHelper.TryParseSearchAssetId(invalidHexQueries[i % invalidHexQueries.Length], null, out _);
        }

        // Measure 500 FilterHosts passes on 5,000 hosts
        const int filterPasses = 500;
        long filterAllocBefore = GC.GetAllocatedBytesForCurrentThread();
        long filterStart = Stopwatch.GetTimestamp();
        int totalMatches = 0;
        for (int i = 0; i < filterPasses; i++)
        {
            AssetHostSearchResult res = AssetHostSearchAndDiffHelper.FilterHosts(
                "nomatch_xyz",
                hosts,
                byId.ContainsKey,
                id => byId[id],
                ArchiveEditor.GetAssetTypeDisplayName);
            totalMatches += res.Hosts.Count;
        }
        TimeSpan filterElapsed = Stopwatch.GetElapsedTime(filterStart);
        long filterAllocBytes = GC.GetAllocatedBytesForCurrentThread() - filterAllocBefore;

        // Measure 500 invalid 0x hex parses
        const int invalidParsePasses = 500;
        long hexAllocBefore = GC.GetAllocatedBytesForCurrentThread();
        long hexStart = Stopwatch.GetTimestamp();
        int invalidCount = 0;
        for (int i = 0; i < invalidParsePasses; i++)
        {
            if (!AssetHostSearchAndDiffHelper.TryParseSearchAssetId(invalidHexQueries[i % invalidHexQueries.Length], null, out _))
                invalidCount++;
        }
        TimeSpan hexElapsed = Stopwatch.GetElapsedTime(hexStart);
        long hexAllocBytes = GC.GetAllocatedBytesForCurrentThread() - hexAllocBefore;

        TestContext.Current.TestOutputHelper?.WriteLine(
            $"FilterHosts ({filterPasses} passes x {hostCount} hosts): {filterElapsed.TotalMilliseconds:F3} ms, {filterAllocBytes:N0} B allocated");
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"TryParseSearchAssetId invalid 0x ({invalidParsePasses} passes): {hexElapsed.TotalMilliseconds:F3} ms, {hexAllocBytes:N0} B allocated");

        Assert.Equal(0, totalMatches);
        Assert.Equal(invalidParsePasses, invalidCount);
        Assert.Equal(0, hexAllocBytes);
    }

    private static AssetHost CreateSyntheticSearchHost(uint assetId, string name, AssetType assetType)
    {
        var record = new AssetRecord
        {
            AssetID = assetId,
            AssetName = name,
            AssetFileName = string.Empty,
            AssetKind = assetType,
            Game = GameVersion.BFBB,
            Platform = Platform.GameCube,
            Data = []
        };
        return AssetHost.FromRecord(record, preferEvilHop: false);
    }

    private static void RunOnSta(Action action)
    {
        ExceptionDispatchInfo captured = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                captured = ExceptionDispatchInfo.Capture(ex);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        captured?.Throw();
    }
}
