using System;
using System.Collections.Generic;
using System.IO;

namespace IndustrialPark.MainWindow.Forms
{
    internal sealed class FileExtensionIconCache
    {
        private readonly HashSet<string> failedExtensions = new(StringComparer.OrdinalIgnoreCase);

        public bool IsFailedExtension(string extension) =>
            failedExtensions.Contains(extension ?? string.Empty);

        public bool TryEnsureIcon<TIcon>(
            string extension,
            string filePath,
            Func<string, bool> hasCachedIcon,
            Func<string, TIcon> extractIcon,
            Action<string, TIcon> storeIcon) where TIcon : class, IDisposable
        {
            ArgumentNullException.ThrowIfNull(hasCachedIcon);
            ArgumentNullException.ThrowIfNull(extractIcon);
            ArgumentNullException.ThrowIfNull(storeIcon);

            string normalizedExtension = extension ?? string.Empty;
            if (hasCachedIcon(normalizedExtension))
                return true;

            if (failedExtensions.Contains(normalizedExtension))
                return false;

            try
            {
                using TIcon icon = extractIcon(filePath);
                if (icon != null)
                {
                    storeIcon(normalizedExtension, icon);
                    return true;
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
            catch (ArgumentException)
            {
            }

            failedExtensions.Add(normalizedExtension);
            return false;
        }
    }
}
