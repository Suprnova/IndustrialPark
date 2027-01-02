using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using IndustrialPark;
using Xunit;
using IndustrialPark.Other;
using IndustrialPark.MainWindow.Forms;
using IndustrialPark.MainWindow;

namespace IndustrialParkTest.MainWindow;

public class CreateGameCubeBannerHelperTests
{
    [Fact]
    public void RenderBannerBitmap_NullSourceThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => { _ = GameCubeBannerDialogHelper.RenderBannerBitmap(null); });
    }

    [Theory]
    [InlineData(192, 64)]
    [InlineData(48, 16)]
    [InlineData(96, 32)]
    public void RenderBannerBitmap_ScalesSourceInto96x32WithoutCroppingCorners(int width, int height)
    {
        using var source = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        source.SetResolution(192f, 192f);

        int halfWidth = width / 2;
        int halfHeight = height / 2;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                Color color = (x < halfWidth, y < halfHeight) switch
                {
                    (true, true) => Color.FromArgb(255, 248, 0, 0),
                    (false, true) => Color.FromArgb(255, 0, 248, 0),
                    (true, false) => Color.FromArgb(255, 0, 0, 248),
                    (false, false) => Color.FromArgb(255, 248, 248, 0)
                };
                source.SetPixel(x, y, color);
            }
        }

        using Bitmap rendered = GameCubeBannerDialogHelper.RenderBannerBitmap(source);

        Assert.Equal(GameCubeBanner.IMAGE_WIDTH, rendered.Width);
        Assert.Equal(GameCubeBanner.IMAGE_HEIGHT, rendered.Height);
        Assert.Equal(PixelFormat.Format32bppArgb, rendered.PixelFormat);

        AssertCornerColor(rendered.GetPixel(0, 0), rMin: 200, gMax: 40, bMax: 40);
        AssertCornerColor(rendered.GetPixel(GameCubeBanner.IMAGE_WIDTH - 1, 0), rMax: 40, gMin: 200, bMax: 40);
        AssertCornerColor(rendered.GetPixel(0, GameCubeBanner.IMAGE_HEIGHT - 1), rMax: 40, gMax: 40, bMin: 200);
        AssertCornerColor(rendered.GetPixel(GameCubeBanner.IMAGE_WIDTH - 1, GameCubeBanner.IMAGE_HEIGHT - 1), rMin: 200, gMin: 200, bMax: 40);
    }

    [Fact]
    public void RenderBannerBitmap_PreservesTransparentPixelsThroughRgb5A1RoundTrip()
    {
        using var source = new Bitmap(192, 64, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(source))
        {
            g.Clear(Color.Transparent);
            using var brush = new SolidBrush(Color.FromArgb(255, 248, 0, 0));
            g.FillRectangle(brush, 96, 0, 96, 64);
        }

        using Bitmap rendered = GameCubeBannerDialogHelper.RenderBannerBitmap(source);

        Assert.Equal(0, rendered.GetPixel(0, 0).A);
        Assert.Equal(0, rendered.GetPixel(20, 16).A);
        Assert.Equal(255, rendered.GetPixel(75, 16).A);
        Assert.Equal(255, rendered.GetPixel(GameCubeBanner.IMAGE_WIDTH - 1, GameCubeBanner.IMAGE_HEIGHT - 1).A);

        var banner = new GameCubeBanner(rendered, "Title", "Creator", "Full Title", "Full Creator", "Description");
        byte[] serialized = banner.Serialize();

        using var stream = new MemoryStream(serialized);
        GameCubeBanner imported = GameCubeBanner.ImportFromStream(stream);
        Assert.NotNull(imported);
        using (imported.Image)
        {
            Assert.Equal(0, imported.Image.GetPixel(0, 0).A);
            Assert.Equal(0, imported.Image.GetPixel(20, 16).A);
            Assert.Equal(255, imported.Image.GetPixel(75, 16).A);
            Assert.Equal(248, imported.Image.GetPixel(75, 16).R);
            Assert.Equal(255, imported.Image.GetPixel(GameCubeBanner.IMAGE_WIDTH - 1, GameCubeBanner.IMAGE_HEIGHT - 1).A);
        }
    }

    [Fact]
    public void RenderBannerBitmap_HandlesOpaque24bppAndIndexedSourceImages()
    {
        using (var rgb24 = new Bitmap(120, 40, PixelFormat.Format24bppRgb))
        {
            using (Graphics g = Graphics.FromImage(rgb24))
                g.Clear(Color.FromArgb(0, 128, 248));

            using Bitmap rendered = GameCubeBannerDialogHelper.RenderBannerBitmap(rgb24);

            Assert.Equal(GameCubeBanner.IMAGE_WIDTH, rendered.Width);
            Assert.Equal(GameCubeBanner.IMAGE_HEIGHT, rendered.Height);
            Assert.Equal(PixelFormat.Format32bppArgb, rendered.PixelFormat);

            Color topLeft = rendered.GetPixel(0, 0);
            Color bottomRight = rendered.GetPixel(GameCubeBanner.IMAGE_WIDTH - 1, GameCubeBanner.IMAGE_HEIGHT - 1);
            Assert.Equal(255, topLeft.A);
            Assert.Equal(255, bottomRight.A);
            Assert.True(topLeft.B >= 200);
            Assert.True(bottomRight.B >= 200);
        }

        using (var indexed = new Bitmap(48, 16, PixelFormat.Format8bppIndexed))
        {
            ColorPalette palette = indexed.Palette;
            palette.Entries[0] = Color.FromArgb(255, 0, 248, 0);
            indexed.Palette = palette;

            using Bitmap rendered = GameCubeBannerDialogHelper.RenderBannerBitmap(indexed);

            Assert.Equal(GameCubeBanner.IMAGE_WIDTH, rendered.Width);
            Assert.Equal(GameCubeBanner.IMAGE_HEIGHT, rendered.Height);
            Assert.Equal(PixelFormat.Format32bppArgb, rendered.PixelFormat);

            Color sample = rendered.GetPixel(48, 16);
            Assert.Equal(255, sample.A);
            Assert.True(sample.G >= 200);
        }
    }

    private static void AssertCornerColor(Color actual, int rMin = 0, int rMax = 255, int gMin = 0, int gMax = 255, int bMin = 0, int bMax = 255)
    {
        Assert.Equal(255, actual.A);
        Assert.InRange(actual.R, rMin, rMax);
        Assert.InRange(actual.G, gMin, gMax);
        Assert.InRange(actual.B, bMin, bMax);
    }

    [Theory]
    [InlineData(".png", true)]
    [InlineData(".PNG", true)]
    [InlineData(".jpg", true)]
    [InlineData(".jpeg", true)]
    [InlineData(".bmp", true)]
    [InlineData(".gif", true)]
    [InlineData(".tif", true)]
    [InlineData(".tiff", true)]
    [InlineData(".bnr", false)]
    [InlineData(".txt", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsSupportedImageExtension_ReturnsExpectedResult(string extension, bool expected)
    {
        Assert.Equal(expected, GameCubeBannerDialogHelper.IsSupportedImageExtension(extension));
    }

    [Theory]
    [InlineData("icon.png", BannerDropKind.Image)]
    [InlineData("C:\\art\\BANNER.JPG", BannerDropKind.Image)]
    [InlineData("opening.bnr", BannerDropKind.Banner)]
    [InlineData("OPENING.BNR", BannerDropKind.Banner)]
    [InlineData("readme.txt", BannerDropKind.None)]
    [InlineData("no_extension", BannerDropKind.None)]
    [InlineData("", BannerDropKind.None)]
    [InlineData("   ", BannerDropKind.None)]
    [InlineData(null, BannerDropKind.None)]
    public void ClassifyDroppedFile_ClassifiesImagesBannersAndUnsupportedFiles(string filePath, BannerDropKind expected)
    {
        Assert.Equal(expected, GameCubeBannerDialogHelper.ClassifyDroppedFile(filePath));
    }

    [Fact]
    public void TryExtractFirstFileDrop_ReturnsFirstNonEmptyPath()
    {
        Assert.True(GameCubeBannerDialogHelper.TryExtractFirstFileDrop(["first.png", "second.bnr"], out string path));
        Assert.Equal("first.png", path);
    }

    [Fact]
    public void TryExtractFirstFileDrop_ReturnsFalseWhenMissingOrEmpty()
    {
        Assert.False(GameCubeBannerDialogHelper.TryExtractFirstFileDrop(null, out string pathNull));
        Assert.Null(pathNull);

        Assert.False(GameCubeBannerDialogHelper.TryExtractFirstFileDrop([], out string pathEmpty));
        Assert.Null(pathEmpty);

        Assert.False(GameCubeBannerDialogHelper.TryExtractFirstFileDrop([""], out string pathBlank));
        Assert.Null(pathBlank);
    }

    [Fact]
    public void CanSaveMetadata_RequiresAllFiveFieldsNonWhitespace()
    {
        Assert.True(GameCubeBannerDialogHelper.CanSaveMetadata("Title", "Creator", "Full Title", "Full Creator", "Description"));
        Assert.False(GameCubeBannerDialogHelper.CanSaveMetadata(" ", "Creator", "Full Title", "Full Creator", "Description"));
        Assert.False(GameCubeBannerDialogHelper.CanSaveMetadata("Title", "", "Full Title", "Full Creator", "Description"));
        Assert.False(GameCubeBannerDialogHelper.CanSaveMetadata("Title", "Creator", null, "Full Creator", "Description"));
        Assert.False(GameCubeBannerDialogHelper.CanSaveMetadata("Title", "Creator", "Full Title", "   ", "Description"));
        Assert.False(GameCubeBannerDialogHelper.CanSaveMetadata("Title", "Creator", "Full Title", "Full Creator", ""));
    }

    [Fact]
    public void TryImportBanner_ValidFile_ReturnsTrueAndLoadsBanner()
    {
        string tempPath = CreateTempValidBannerFile();
        try
        {
            bool imported = GameCubeBannerDialogHelper.TryImportBanner(tempPath, out GameCubeBanner banner, out string errorMessage);

            Assert.True(imported);
            Assert.Null(errorMessage);
            Assert.NotNull(banner);
            using (banner.Image)
            {
                Assert.NotNull(banner.Image);
                Assert.Equal(GameCubeBanner.IMAGE_WIDTH, banner.Image.Width);
                Assert.Equal(GameCubeBanner.IMAGE_HEIGHT, banner.Image.Height);
                Assert.Equal("Title", banner.Title);
                Assert.Equal("Creator", banner.Creator);
                Assert.Equal("Full Title", banner.TitleFull);
                Assert.Equal("Full Creator", banner.CreatorFull);
                Assert.Equal("Description", banner.Description);
            }
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }
    }

    [Fact]
    public void TryImportBanner_MissingFile_ReturnsFalseWithFormattedError()
    {
        string missingPath = Path.Combine(Path.GetTempPath(), $"missing_banner_{Guid.NewGuid():N}.bnr");

        bool imported = GameCubeBannerDialogHelper.TryImportBanner(missingPath, out GameCubeBanner banner, out string errorMessage);

        Assert.False(imported);
        Assert.Null(banner);
        Assert.NotNull(errorMessage);
        Assert.StartsWith("Failed to import banner: ", errorMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void TryImportBanner_CorruptFileReturningNull_ReturnsFalseWithError()
    {
        string tempPath = Path.Combine(Path.GetTempPath(), $"corrupt_banner_{Guid.NewGuid():N}.bnr");
        File.WriteAllBytes(tempPath, [0x4E, 0x4F, 0x50, 0x45]);
        try
        {
            bool imported = GameCubeBannerDialogHelper.TryImportBanner(tempPath, out GameCubeBanner banner, out string errorMessage);

            Assert.False(imported);
            Assert.Null(banner);
            Assert.Equal("Failed to import banner.", errorMessage);
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void TryImportBanner_InvalidOrEmptyPath_ReturnsFalseWithFormattedError(string invalidPath)
    {
        bool imported = GameCubeBannerDialogHelper.TryImportBanner(invalidPath, out GameCubeBanner banner, out string errorMessage);

        Assert.False(imported);
        Assert.Null(banner);
        Assert.NotNull(errorMessage);
        Assert.StartsWith("Failed to import banner: ", errorMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void TryOpenStartupBanner_MissingFile_ShowsOwnedErrorAndDoesNotShowForm()
    {
        string missingPath = Path.Combine(Path.GetTempPath(), $"missing_startup_{Guid.NewGuid():N}.bnr");
        var expectedOwner = new StubWindow(new IntPtr(707));
        IWin32Window capturedOwner = null;
        string capturedText = null;
        string capturedCaption = null;
        MessageBoxButtons? capturedButtons = null;
        MessageBoxIcon? capturedIcon = null;
        int showCalls = 0;

        using (IndustrialPark.Other.MessageBox.OverrideForTesting(
            (resolvedOwner, text, caption, buttons, icon, _) =>
            {
                capturedOwner = resolvedOwner;
                capturedText = text;
                capturedCaption = caption;
                capturedButtons = buttons;
                capturedIcon = icon;
                return DialogResult.OK;
            },
            owner => ModalOwnerResolver.Resolve(owner, () => null, () => null)))
        {
            bool opened = MainForm.TryOpenStartupBanner(missingPath, expectedOwner, (_, _) => showCalls++);
            Assert.False(opened);
        }

        Assert.Equal(0, showCalls);
        Assert.Same(expectedOwner, capturedOwner);
        Assert.NotNull(capturedText);
        Assert.StartsWith("Failed to import banner: ", capturedText, StringComparison.Ordinal);
        Assert.Equal("Error", capturedCaption);
        Assert.Equal(MessageBoxButtons.OK, capturedButtons);
        Assert.Equal(MessageBoxIcon.Error, capturedIcon);
    }

    [Fact]
    public void TryOpenStartupBanner_CorruptFile_ShowsOwnedErrorAndDoesNotShowForm()
    {
        string tempPath = Path.Combine(Path.GetTempPath(), $"corrupt_startup_{Guid.NewGuid():N}.bnr");
        File.WriteAllBytes(tempPath, [0x42, 0x4E, 0x52, 0x31]); // Truncated BNR1
        var expectedOwner = new StubWindow(new IntPtr(808));
        IWin32Window capturedOwner = null;
        string capturedText = null;
        string capturedCaption = null;
        MessageBoxButtons? capturedButtons = null;
        MessageBoxIcon? capturedIcon = null;
        int showCalls = 0;

        try
        {
            using (IndustrialPark.Other.MessageBox.OverrideForTesting(
                (resolvedOwner, text, caption, buttons, icon, _) =>
                {
                    capturedOwner = resolvedOwner;
                    capturedText = text;
                    capturedCaption = caption;
                    capturedButtons = buttons;
                    capturedIcon = icon;
                    return DialogResult.OK;
                },
                owner => ModalOwnerResolver.Resolve(owner, () => null, () => null)))
            {
                bool opened = MainForm.TryOpenStartupBanner(tempPath, expectedOwner, (_, _) => showCalls++);
                Assert.False(opened);
            }
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }

        Assert.Equal(0, showCalls);
        Assert.Same(expectedOwner, capturedOwner);
        Assert.Equal("Failed to import banner.", capturedText);
        Assert.Equal("Error", capturedCaption);
        Assert.Equal(MessageBoxButtons.OK, capturedButtons);
        Assert.Equal(MessageBoxIcon.Error, capturedIcon);
    }

    [Fact]
    public void TryOpenStartupBanner_ValidFile_InvokesShowBannerWithoutAlert()
    {
        string tempPath = CreateTempValidBannerFile();
        var expectedOwner = new StubWindow(new IntPtr(909));
        int alertCalls = 0;
        int showCalls = 0;
        string receivedPath = null;
        GameCubeBanner receivedBanner = null;

        try
        {
            using (IndustrialPark.Other.MessageBox.OverrideForTesting(
                (_, _, _, _, _, _) =>
                {
                    alertCalls++;
                    return DialogResult.OK;
                },
                owner => ModalOwnerResolver.Resolve(owner, () => null, () => null)))
            {
                bool opened = MainForm.TryOpenStartupBanner(tempPath, expectedOwner, (banner, path) =>
                {
                    showCalls++;
                    receivedBanner = banner;
                    receivedPath = path;
                });

                Assert.True(opened);
            }

            Assert.Equal(0, alertCalls);
            Assert.Equal(1, showCalls);
            Assert.Equal(tempPath, receivedPath);
            Assert.NotNull(receivedBanner);
            using (receivedBanner.Image)
            {
                Assert.Equal("Title", receivedBanner.Title);
            }
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }
    }

    [Fact]
    public void CreateGameCubeBannerSource_AllMessageBoxCallsPassModalOwnerResolver()
    {
        string repoRoot = FindRepositoryRoot();
        string formPath = Path.Combine(repoRoot, "IndustrialPark", "MainWindow", "Forms", "CreateGameCubeBanner.cs");
        string source = File.ReadAllText(formPath);

        MatchCollection matches = Regex.Matches(source, @"MessageBox\.Show\s*\(([^;]+)\)");
        Assert.True(matches.Count >= 7, $"Expected at least 7 MessageBox.Show calls in CreateGameCubeBanner.cs, found {matches.Count}.");
        Assert.All(matches.Cast<Match>(), match =>
            Assert.Contains("ModalOwnerResolver.Resolve(this)", match.Groups[1].Value, StringComparison.Ordinal));
    }

    private static string CreateTempValidBannerFile()
    {
        string tempPath = Path.Combine(Path.GetTempPath(), $"valid_banner_{Guid.NewGuid():N}.bnr");
        using var bitmap = new Bitmap(GameCubeBanner.IMAGE_WIDTH, GameCubeBanner.IMAGE_HEIGHT, PixelFormat.Format32bppArgb);
        var banner = new GameCubeBanner(bitmap, "Title", "Creator", "Full Title", "Full Creator", "Description");
        Assert.True(banner.SaveToFile(tempPath));
        return tempPath;
    }

    private static string FindRepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "IndustrialPark.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new InvalidOperationException($"Could not locate IndustrialPark.sln above '{AppContext.BaseDirectory}'.");
    }

    private sealed class StubWindow(IntPtr handle) : IWin32Window
    {
        public IntPtr Handle { get; } = handle;
    }
}
