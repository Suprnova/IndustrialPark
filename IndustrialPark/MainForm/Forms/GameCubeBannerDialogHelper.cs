using System;
using System.IO;

namespace IndustrialPark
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
