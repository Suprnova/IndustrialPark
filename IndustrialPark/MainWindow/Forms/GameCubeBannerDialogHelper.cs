using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using IndustrialPark.Other;

namespace IndustrialPark.MainWindow.Forms
{
    public enum BannerDropKind
    {
        None,
        Image,
        Banner
    }

    public static class GameCubeBannerDialogHelper
    {
        private static readonly string[] SupportedImageExtensions =
        [
            ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tiff", ".tif"
        ];

        public static Bitmap RenderBannerBitmap(Image sourceImage)
        {
            if (sourceImage == null)
                throw new ArgumentNullException(nameof(sourceImage));

            Bitmap bitmap = new Bitmap(
                GameCubeBanner.IMAGE_WIDTH,
                GameCubeBanner.IMAGE_HEIGHT,
                PixelFormat.Format32bppArgb);
            try
            {
                using Graphics graphics = Graphics.FromImage(bitmap);
                graphics.Clear(Color.Transparent);
                graphics.CompositingMode = CompositingMode.SourceCopy;
                graphics.PixelOffsetMode = PixelOffsetMode.Half;

                using ImageAttributes attributes = new ImageAttributes();
                attributes.SetWrapMode(WrapMode.TileFlipXY);

                graphics.DrawImage(
                    sourceImage,
                    new Rectangle(0, 0, GameCubeBanner.IMAGE_WIDTH, GameCubeBanner.IMAGE_HEIGHT),
                    0,
                    0,
                    sourceImage.Width,
                    sourceImage.Height,
                    GraphicsUnit.Pixel,
                    attributes);

                return bitmap;
            }
            catch
            {
                bitmap.Dispose();
                throw;
            }
        }

        public static bool IsSupportedImageExtension(string extension)
        {
            if (string.IsNullOrEmpty(extension))
                return false;

            foreach (string supported in SupportedImageExtensions)
            {
                if (string.Equals(supported, extension, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        public static BannerDropKind ClassifyDroppedFile(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                return BannerDropKind.None;

            string extension = Path.GetExtension(filePath);
            if (IsSupportedImageExtension(extension))
                return BannerDropKind.Image;

            if (string.Equals(extension, GameCubeBanner.DEFAULT_FILE_EXTENSION, StringComparison.OrdinalIgnoreCase))
                return BannerDropKind.Banner;

            return BannerDropKind.None;
        }

        public static bool TryExtractFirstFileDrop(string[] files, out string filePath)
        {
            if (files != null && files.Length > 0 && !string.IsNullOrEmpty(files[0]))
            {
                filePath = files[0];
                return true;
            }

            filePath = null;
            return false;
        }

        public static bool TryImportBanner(string filepath, out GameCubeBanner banner, out string errorMessage)
        {
            banner = null;
            errorMessage = null;

            try
            {
                banner = GameCubeBanner.ImportFromFile(filepath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                errorMessage = $"Failed to import banner: {ex.Message}";
                return false;
            }

            if (banner == null)
            {
                errorMessage = "Failed to import banner.";
                return false;
            }

            return true;
        }

        public static bool CanSaveMetadata(
            string title,
            string creator,
            string titleFull,
            string creatorFull,
            string description) =>
            !string.IsNullOrWhiteSpace(title) &&
            !string.IsNullOrWhiteSpace(creator) &&
            !string.IsNullOrWhiteSpace(titleFull) &&
            !string.IsNullOrWhiteSpace(creatorFull) &&
            !string.IsNullOrWhiteSpace(description);
    }
}
