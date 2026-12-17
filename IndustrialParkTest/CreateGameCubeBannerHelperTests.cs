using IndustrialPark;
using Xunit;

namespace IndustrialParkTest;

public class CreateGameCubeBannerHelperTests
{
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
}
