using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Threading;
using System.Threading.Tasks;

namespace IndustrialPark.MainWindow.Other
{
    internal sealed class TemplateRefreshCoordinator
    {
        private long generation;

        public long NextGeneration() => Interlocked.Increment(ref generation);

        public bool IsCurrent(long candidateGeneration) =>
            candidateGeneration == Volatile.Read(ref generation);

        public async Task<bool> RefreshAsync(
            Func<Task<TemplateIoResult<string[]>>> listTemplatesAsync,
            Func<bool> isDisposed,
            Action<TemplateIoResult<string[]>> applyResult)
        {
            if (isDisposed())
                return false;

            long requestGeneration = NextGeneration();
            TemplateIoResult<string[]> listResult = await listTemplatesAsync();

            if (isDisposed() || !IsCurrent(requestGeneration))
                return false;

            applyResult(listResult);
            return true;
        }
    }

    internal readonly record struct TemplateIoResult(bool Success, string ErrorMessage)
    {
        public static TemplateIoResult Ok() => new(true, null);
        public static TemplateIoResult Fail(string errorMessage) => new(false, errorMessage);
    }

    internal readonly record struct TemplateIoResult<T>(bool Success, T Value, string ErrorMessage)
    {
        public static TemplateIoResult<T> Ok(T value) => new(true, value, null);
        public static TemplateIoResult<T> Fail(string errorMessage) => new(false, default, errorMessage);
    }

    internal static class UserTemplateStore
    {
        private static bool IsTemplateIoException(Exception ex) =>
            ex is IOException
                or UnauthorizedAccessException
                or SecurityException
                or NotSupportedException
                or ArgumentException;

        internal static TemplateIoResult TryEnsureTemplatesDirectory(string folderPath)
        {
            if (string.IsNullOrWhiteSpace(folderPath))
                return TemplateIoResult.Fail("User templates folder path is invalid.");

            try
            {
                if (!Directory.Exists(folderPath))
                    Directory.CreateDirectory(folderPath);
                return TemplateIoResult.Ok();
            }
            catch (Exception ex) when (IsTemplateIoException(ex))
            {
                return TemplateIoResult.Fail($"Unable to create user templates folder \"{folderPath}\": {ex.Message}");
            }
        }

        internal static TemplateIoResult<string[]> TryListTemplateNames(string folderPath)
        {
            if (string.IsNullOrWhiteSpace(folderPath))
                return TemplateIoResult<string[]>.Ok([]);

            try
            {
                if (!Directory.Exists(folderPath))
                    return TemplateIoResult<string[]>.Ok([]);

                var names = new List<string>();
                foreach (string filePath in Directory.EnumerateFiles(folderPath))
                {
                    string fileName = Path.GetFileName(filePath);
                    if (!string.IsNullOrEmpty(fileName))
                        names.Add(fileName);
                }

                return TemplateIoResult<string[]>.Ok(names.ToArray());
            }
            catch (Exception ex) when (IsTemplateIoException(ex))
            {
                return TemplateIoResult<string[]>.Fail($"Unable to list user templates in \"{folderPath}\": {ex.Message}");
            }
        }

        internal static TemplateIoResult<string[]> EnsureAndListTemplateNames(string folderPath)
        {
            var ensureResult = TryEnsureTemplatesDirectory(folderPath);
            if (!ensureResult.Success)
                return TemplateIoResult<string[]>.Fail(ensureResult.ErrorMessage);

            return TryListTemplateNames(folderPath);
        }

        internal static TemplateIoResult<string> TryReadTemplateText(string folderPath, string templateName)
        {
            string fileName = Path.GetFileName(templateName);
            if (string.IsNullOrWhiteSpace(folderPath) || string.IsNullOrWhiteSpace(fileName))
                return TemplateIoResult<string>.Fail("Invalid template name.");

            try
            {
                string path = Path.Combine(folderPath, fileName);
                return TemplateIoResult<string>.Ok(File.ReadAllText(path));
            }
            catch (Exception ex) when (IsTemplateIoException(ex))
            {
                return TemplateIoResult<string>.Fail($"Unable to read template \"{fileName}\": {ex.Message}");
            }
        }

        internal static TemplateIoResult TryWriteTemplateText(string folderPath, string templateName, string content)
        {
            string fileName = Path.GetFileName(templateName);
            if (string.IsNullOrWhiteSpace(folderPath) || string.IsNullOrWhiteSpace(fileName))
                return TemplateIoResult.Fail("Invalid template name.");

            try
            {
                if (!Directory.Exists(folderPath))
                    Directory.CreateDirectory(folderPath);

                string path = Path.Combine(folderPath, fileName);
                File.WriteAllText(path, content ?? string.Empty);
                return TemplateIoResult.Ok();
            }
            catch (Exception ex) when (IsTemplateIoException(ex))
            {
                return TemplateIoResult.Fail($"Unable to save template \"{fileName}\": {ex.Message}");
            }
        }

        internal static TemplateIoResult TryDeleteTemplate(string folderPath, string templateName)
        {
            string fileName = Path.GetFileName(templateName);
            if (string.IsNullOrWhiteSpace(folderPath) || string.IsNullOrWhiteSpace(fileName))
                return TemplateIoResult.Fail("Invalid template name.");

            try
            {
                string path = Path.Combine(folderPath, fileName);
                if (!File.Exists(path))
                    return TemplateIoResult.Ok();

                File.Delete(path);
                return TemplateIoResult.Ok();
            }
            catch (Exception ex) when (IsTemplateIoException(ex))
            {
                return TemplateIoResult.Fail($"Unable to delete template \"{fileName}\": {ex.Message}");
            }
        }

        internal static TemplateIoResult TryRenameTemplate(string folderPath, string currentName, string newName)
        {
            string currentFileName = Path.GetFileName(currentName);
            string newFileName = Path.GetFileName(newName);
            if (string.IsNullOrWhiteSpace(folderPath) ||
                string.IsNullOrWhiteSpace(currentFileName) ||
                string.IsNullOrWhiteSpace(newFileName))
                return TemplateIoResult.Fail("Invalid template name.");

            try
            {
                string sourcePath = Path.Combine(folderPath, currentFileName);
                string destinationPath = Path.Combine(folderPath, newFileName);

                if (!File.Exists(sourcePath))
                    return TemplateIoResult.Fail($"Unable to rename template \"{currentFileName}\": template file was not found.");

                if (!string.Equals(sourcePath, destinationPath, StringComparison.OrdinalIgnoreCase) &&
                    File.Exists(destinationPath))
                    return TemplateIoResult.Fail($"Unable to rename template \"{currentFileName}\": a template named \"{newFileName}\" already exists.");

                File.Move(sourcePath, destinationPath);
                return TemplateIoResult.Ok();
            }
            catch (Exception ex) when (IsTemplateIoException(ex))
            {
                return TemplateIoResult.Fail($"Unable to rename template \"{currentFileName}\" to \"{newFileName}\": {ex.Message}");
            }
        }

        internal static (bool Success, bool IsValidationError, string ErrorMessage) TrySaveClipboardTemplate(
            string folderPath,
            string clipboardText)
        {
            if (!UserTemplateClipboardParser.TryExtractTemplateFileNameFromJson(clipboardText, out string templateName, out string parseError))
                return (false, true, parseError);

            var writeResult = TryWriteTemplateText(folderPath, templateName, clipboardText);
            return writeResult.Success
                ? (true, false, null)
                : (false, false, writeResult.ErrorMessage);
        }

        internal static bool TryCopyTemplateText(string text, Action<string> setClipboardText, out string errorMessage)
        {
            errorMessage = null;
            if (string.IsNullOrEmpty(text) || setClipboardText == null)
                return false;

            try
            {
                setClipboardText(text);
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
    }
}
