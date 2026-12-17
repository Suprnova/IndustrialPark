using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows.Forms;
using Xunit;

namespace IndustrialParkTest;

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
