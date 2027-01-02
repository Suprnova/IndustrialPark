using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace IndustrialPark.MainWindow.Forms
{
    /// <summary>
    /// Clipboard path sanitization and STA/OLE read/write error handling for Open Level.
    /// </summary>
    internal static class OpenLevelClipboardHelper
    {
        public static bool TrySanitizeClipboardPath(string clipboardText, out string sanitizedPath)
        {
            if (string.IsNullOrWhiteSpace(clipboardText))
            {
                sanitizedPath = string.Empty;
                return false;
            }

            sanitizedPath = clipboardText.Trim();
            return sanitizedPath.Length > 0;
        }

        public static bool TryCopySelectedPath(
            IReadOnlyList<string> selectedPaths,
            Action<string> setClipboardText,
            out string errorMessage)
        {
            errorMessage = null;
            if (selectedPaths == null || selectedPaths.Count == 0 || setClipboardText == null)
                return false;

            if (!TrySanitizeClipboardPath(selectedPaths[0], out string sanitizedPath))
                return false;

            try
            {
                setClipboardText(sanitizedPath);
                return true;
            }
            catch (ExternalException ex)
            {
                errorMessage = ex.Message;
                return false;
            }
            catch (ThreadStateException ex)
            {
                errorMessage = ex.Message;
                return false;
            }
        }

        public static bool TryReadClipboardPath(
            Func<string> getClipboardText,
            out string sanitizedPath,
            out string errorMessage)
        {
            sanitizedPath = string.Empty;
            errorMessage = null;
            if (getClipboardText == null)
                return false;

            string rawText;
            try
            {
                rawText = getClipboardText();
            }
            catch (ExternalException ex)
            {
                errorMessage = ex.Message;
                return false;
            }
            catch (ThreadStateException ex)
            {
                errorMessage = ex.Message;
                return false;
            }

            return TrySanitizeClipboardPath(rawText, out sanitizedPath);
        }
    }
}
