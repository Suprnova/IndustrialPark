using IndustrialPark.Archives;
using IndustrialPark.Assets;
using Newtonsoft.Json;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace IndustrialPark
{
    public partial class UserTemplateManager : OwnerFocusForm
    {
        public static string UserTemplatesFolder => Path.Combine(MainForm.PathToUserFolder, "UserTemplates");

        private readonly TemplateRefreshCoordinator refreshCoordinator = new();
        private bool isTemplateOperationInProgress;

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

        public UserTemplateManager()
        {
            InitializeComponent();
        }

        protected override bool HideOnUserClose => true;

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);

            if (Visible && !IsDisposed && !Disposing)
                _ = UpdateListBoxAsync(showErrors: false);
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

        internal void ApplyTemplateNames(IReadOnlyList<string> names)
        {
            if (IsDisposed || Disposing || listBoxTemplates == null || listBoxTemplates.IsDisposed)
                return;

            refreshCoordinator.NextGeneration();
            PopulateListBox(names);
        }

        private void PopulateListBox(IReadOnlyList<string> names)
        {
            if (IsDisposed || Disposing || listBoxTemplates == null || listBoxTemplates.IsDisposed)
                return;

            listBoxTemplates.BeginUpdate();
            try
            {
                listBoxTemplates.Items.Clear();

                if (names != null)
                {
                    for (int i = 0; i < names.Count; i++)
                        listBoxTemplates.Items.Add(names[i]);
                }
            }
            finally
            {
                listBoxTemplates.EndUpdate();
            }
        }

        internal Task UpdateListBoxAsync(bool showErrors = true)
        {
            if (IsDisposed || Disposing)
                return Task.CompletedTask;

            string folder = UserTemplatesFolder;
            return refreshCoordinator.RefreshAsync(
                listTemplatesAsync: () => Task.Run(() => EnsureAndListTemplateNames(folder)),
                isDisposed: () => IsDisposed || Disposing,
                applyResult: listResult =>
                {
                    string[] names = listResult.Success ? listResult.Value : [];
                    PopulateListBox(names);

                    if (!listResult.Success && showErrors && !IsDisposed && !Disposing)
                        MessageBox.Show(listResult.ErrorMessage, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);

                    var mainForm = Program.MainForm;
                    if (mainForm != null && !mainForm.IsDisposed && !mainForm.Disposing)
                        mainForm.ApplyUserTemplateNames(names);
                });
        }

        private void listBox1_KeyDown(object sender, KeyEventArgs e)
        {
            if ((listBoxTemplates.SelectedItem != null) && (e.KeyCode == Keys.Delete))
                buttonDelete_Click(sender, e);
        }

        private const int MaxTemplateFileNameLength = 200;

        internal static string SanitizeTemplateFileName(string name) =>
            ExportPathSanitizer.SanitizeFileName(name, fallbackName: string.Empty, maxLength: MaxTemplateFileNameLength);

        internal static string BuildTemplateFileName(IEnumerable<AssetClipboard> clipboard)
        {
            if (clipboard == null)
                return string.Empty;

            var parts = new List<string>();
            foreach (var asset in clipboard)
            {
                if (asset?.AHDR == null)
                    continue;
                parts.Add($"[{asset.AHDR.assetType}][{asset.AHDR.assetName}]");
            }

            if (parts.Count == 0)
                return string.Empty;

            string sanitized = SanitizeTemplateFileName(string.Concat(parts));
            return string.IsNullOrEmpty(sanitized) ? "Template" : sanitized;
        }

        private static bool ReadNextNonCommentToken(JsonTextReader reader)
        {
            while (reader.Read())
            {
                if (reader.TokenType != JsonToken.Comment)
                    return true;
            }

            return false;
        }

        private static AssetType ParseClipboardAssetTypeToken(JsonTextReader reader)
        {
            if (reader.TokenType == JsonToken.Null)
                return default;

            if (reader.TokenType == JsonToken.String)
            {
                string s = reader.Value as string;
                if (!string.IsNullOrEmpty(s))
                {
                    if (LegacyAssetNameTable.TryParse(s, out var kind))
                        return kind.AssetType;
                    if (s.Length <= 4)
                        return EvilHopExtensions.AssetTypeFromCode(s);
                }

                return default;
            }

            if (reader.TokenType == JsonToken.Integer)
            {
                long raw = Convert.ToInt64(reader.Value, CultureInfo.InvariantCulture);
                if (raw >= 0x20202020L && raw <= uint.MaxValue)
                    return (AssetType)(uint)raw;
                if (LegacyAssetNameTable.TryParseLegacyAssetTypeOrdinal((int)raw, out var legacyKind))
                    return legacyKind.AssetType;

                return default;
            }

            reader.Skip();
            return default;
        }

        private static bool TryReadAhdrHeaderFields(
            JsonTextReader reader,
            out AssetType assetType,
            out string assetName,
            out string errorMessage)
        {
            assetType = default;
            assetName = null;
            errorMessage = null;

            while (ReadNextNonCommentToken(reader))
            {
                if (reader.TokenType == JsonToken.EndObject)
                    return true;

                if (reader.TokenType != JsonToken.PropertyName)
                {
                    errorMessage = "Error pasting objects from clipboard: Unexpected token while reading AHDR object. Are you sure you have assets copied?";
                    return false;
                }

                string propertyName = reader.Value as string;
                if (!ReadNextNonCommentToken(reader))
                {
                    errorMessage = "Error pasting objects from clipboard: Unexpected end while reading AHDR object. Are you sure you have assets copied?";
                    return false;
                }

                if (string.Equals(propertyName, "assetType", StringComparison.Ordinal))
                {
                    assetType = ParseClipboardAssetTypeToken(reader);
                }
                else if (string.Equals(propertyName, "assetName", StringComparison.Ordinal))
                {
                    if (reader.TokenType == JsonToken.Null)
                    {
                        assetName = null;
                    }
                    else if (reader.TokenType == JsonToken.String)
                    {
                        assetName = reader.Value as string;
                    }
                    else if (reader.TokenType == JsonToken.StartObject || reader.TokenType == JsonToken.StartArray)
                    {
                        errorMessage = "Error pasting objects from clipboard: Invalid assetName in AHDR object. Are you sure you have assets copied?";
                        return false;
                    }
                    else
                    {
                        assetName = Convert.ToString(reader.Value, CultureInfo.InvariantCulture);
                    }
                }
                else
                {
                    reader.Skip();
                }
            }

            errorMessage = "Error pasting objects from clipboard: Unexpected end while reading AHDR object. Are you sure you have assets copied?";
            return false;
        }

        private static bool TryReadAssetClipboardElement(
            JsonTextReader reader,
            out bool hasAhdr,
            out AssetType assetType,
            out string assetName,
            out string errorMessage)
        {
            hasAhdr = false;
            assetType = default;
            assetName = null;
            errorMessage = null;

            while (ReadNextNonCommentToken(reader))
            {
                if (reader.TokenType == JsonToken.EndObject)
                    return true;

                if (reader.TokenType != JsonToken.PropertyName)
                {
                    errorMessage = "Error pasting objects from clipboard: Unexpected token while reading asset object. Are you sure you have assets copied?";
                    return false;
                }

                string propertyName = reader.Value as string;
                if (!ReadNextNonCommentToken(reader))
                {
                    errorMessage = "Error pasting objects from clipboard: Unexpected end while reading asset object. Are you sure you have assets copied?";
                    return false;
                }

                if (string.Equals(propertyName, "AHDR", StringComparison.OrdinalIgnoreCase))
                {
                    if (reader.TokenType == JsonToken.Null)
                    {
                        hasAhdr = false;
                        continue;
                    }

                    if (reader.TokenType != JsonToken.StartObject)
                    {
                        errorMessage = "Error pasting objects from clipboard: Expected AHDR object in clipboard JSON. Are you sure you have assets copied?";
                        return false;
                    }

                    if (!TryReadAhdrHeaderFields(reader, out assetType, out assetName, out errorMessage))
                        return false;

                    hasAhdr = true;
                }
                else
                {
                    reader.Skip();
                }
            }

            errorMessage = "Error pasting objects from clipboard: Unexpected end while reading asset object. Are you sure you have assets copied?";
            return false;
        }

        private sealed class SharedCharArrayPool : IArrayPool<char>
        {
            public static readonly SharedCharArrayPool Instance = new();

            public char[] Rent(int minimumLength) => ArrayPool<char>.Shared.Rent(minimumLength);

            public void Return(char[] array)
            {
                if (array != null)
                    ArrayPool<char>.Shared.Return(array);
            }
        }

        internal static bool TryExtractTemplateFileNameFromJson(string json, out string templateName, out string errorMessage)
        {
            templateName = string.Empty;
            errorMessage = null;

            if (string.IsNullOrWhiteSpace(json))
            {
                errorMessage = "Error pasting objects from clipboard: clipboard does not contain any valid assets.";
                return false;
            }

            try
            {
                using var stringReader = new StringReader(json);
                using var reader = new JsonTextReader(stringReader) { ArrayPool = SharedCharArrayPool.Instance };

                if (!ReadNextNonCommentToken(reader))
                {
                    errorMessage = "Error pasting objects from clipboard: clipboard does not contain any valid assets.";
                    return false;
                }

                if (reader.TokenType == JsonToken.Null)
                {
                    if (ReadNextNonCommentToken(reader))
                    {
                        errorMessage = "Error pasting objects from clipboard: Additional text encountered after finished reading JSON content. Are you sure you have assets copied?";
                        return false;
                    }

                    errorMessage = "Error pasting objects from clipboard: clipboard does not contain any valid assets.";
                    return false;
                }

                if (reader.TokenType != JsonToken.StartArray)
                {
                    errorMessage = "Error pasting objects from clipboard: Clipboard JSON must be a JSON array. Are you sure you have assets copied?";
                    return false;
                }

                var nameBuilder = new StringBuilder();
                int validAssetCount = 0;

                while (ReadNextNonCommentToken(reader))
                {
                    if (reader.TokenType == JsonToken.EndArray)
                        break;

                    if (reader.TokenType == JsonToken.Null)
                        continue;

                    if (reader.TokenType != JsonToken.StartObject)
                    {
                        errorMessage = "Error pasting objects from clipboard: Expected asset object in clipboard JSON array. Are you sure you have assets copied?";
                        return false;
                    }

                    if (!TryReadAssetClipboardElement(reader, out bool hasAhdr, out AssetType assetType, out string assetName, out errorMessage))
                        return false;

                    if (hasAhdr)
                    {
                        validAssetCount++;
                        nameBuilder.Append('[').Append(assetType).Append("][").Append(assetName).Append(']');
                    }
                }

                if (reader.TokenType != JsonToken.EndArray)
                {
                    errorMessage = "Error pasting objects from clipboard: Unexpected end when reading JSON array. Are you sure you have assets copied?";
                    return false;
                }

                if (ReadNextNonCommentToken(reader))
                {
                    errorMessage = "Error pasting objects from clipboard: Additional text encountered after finished reading JSON content. Are you sure you have assets copied?";
                    return false;
                }

                if (validAssetCount == 0)
                {
                    errorMessage = "Error pasting objects from clipboard: clipboard does not contain any valid assets.";
                    return false;
                }

                string sanitized = SanitizeTemplateFileName(nameBuilder.ToString());
                templateName = string.IsNullOrEmpty(sanitized) ? "Template" : sanitized;
                return true;
            }
            catch (JsonException ex)
            {
                errorMessage = "Error pasting objects from clipboard: " + ex.Message + ". Are you sure you have assets copied?";
                return false;
            }
        }

        private async void buttonCopy_Click(object sender, EventArgs e)
        {
            if (isTemplateOperationInProgress || IsDisposed || Disposing)
                return;

            if (listBoxTemplates.SelectedItem is not string templateName)
                return;

            isTemplateOperationInProgress = true;
            try
            {
                string folder = UserTemplatesFolder;
                var readResult = await Task.Run(() => TryReadTemplateText(folder, templateName));
                if (IsDisposed || Disposing)
                    return;

                if (!readResult.Success)
                {
                    MessageBox.Show(readResult.ErrorMessage, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                if (!string.IsNullOrEmpty(readResult.Value) &&
                    !TryCopyTemplateText(readResult.Value, Clipboard.SetText, out string copyError) &&
                    !IsDisposed &&
                    !Disposing)
                {
                    string message = string.IsNullOrEmpty(copyError)
                        ? "Unable to copy template to clipboard."
                        : $"Unable to copy template to clipboard: {copyError}";
                    MessageBox.Show(message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            finally
            {
                isTemplateOperationInProgress = false;
            }
        }

        private async void buttonPaste_Click(object sender, EventArgs e)
        {
            if (isTemplateOperationInProgress || IsDisposed || Disposing)
                return;

            isTemplateOperationInProgress = true;
            try
            {
                string clipboardText;
                try
                {
                    clipboardText = Clipboard.GetText();
                }
                catch (Exception ex)
                {
                    if (!IsDisposed && !Disposing)
                        MessageBox.Show("Error pasting objects from clipboard: " + ex.Message + ". Are you sure you have assets copied?");
                    return;
                }

                string folder = UserTemplatesFolder;
                var pasteResult = await Task.Run(() =>
                {
                    if (!TryExtractTemplateFileNameFromJson(clipboardText, out string templateName, out string parseError))
                        return (Success: false, IsValidationError: true, ErrorMessage: parseError);

                    var writeResult = TryWriteTemplateText(folder, templateName, clipboardText);
                    if (!writeResult.Success)
                        return (Success: false, IsValidationError: false, ErrorMessage: writeResult.ErrorMessage);

                    return (Success: true, IsValidationError: false, ErrorMessage: (string)null);
                });

                if (IsDisposed || Disposing)
                    return;

                if (!pasteResult.Success)
                {
                    if (pasteResult.IsValidationError)
                        MessageBox.Show(pasteResult.ErrorMessage);
                    else
                        MessageBox.Show(pasteResult.ErrorMessage, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                await UpdateListBoxAsync();
            }
            finally
            {
                isTemplateOperationInProgress = false;
            }
        }

        private async void buttonDelete_Click(object sender, EventArgs e)
        {
            if (isTemplateOperationInProgress || IsDisposed || Disposing)
                return;

            if (listBoxTemplates.SelectedItem is not string templateName)
                return;

            isTemplateOperationInProgress = true;
            try
            {
                string folder = UserTemplatesFolder;
                var deleteResult = await Task.Run(() => TryDeleteTemplate(folder, templateName));
                if (IsDisposed || Disposing)
                    return;

                if (!deleteResult.Success)
                {
                    MessageBox.Show(deleteResult.ErrorMessage, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                await UpdateListBoxAsync();
            }
            finally
            {
                isTemplateOperationInProgress = false;
            }
        }

        private void listBoxTemplates_MouseDoubleClick(object sender, MouseEventArgs e)
        {
            buttonRename_Click(null, null);
        }

        private async void buttonRename_Click(object sender, EventArgs e)
        {
            if (isTemplateOperationInProgress || IsDisposed || Disposing)
                return;

            if (listBoxTemplates.SelectedItem is not string currentName)
                return;

            isTemplateOperationInProgress = true;
            try
            {
                string newName = EditName.GetName(currentName, "Template Name", out bool okED, this);
                if (!okED || IsDisposed || Disposing)
                    return;

                string sanitizedName = SanitizeTemplateFileName(newName);
                if (string.IsNullOrEmpty(sanitizedName))
                {
                    MessageBox.Show("Invalid template name.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                if (string.Equals(currentName, sanitizedName, StringComparison.Ordinal))
                    return;

                string folder = UserTemplatesFolder;
                var renameResult = await Task.Run(() => TryRenameTemplate(folder, currentName, sanitizedName));
                if (IsDisposed || Disposing)
                    return;

                if (!renameResult.Success)
                {
                    MessageBox.Show(renameResult.ErrorMessage, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                await UpdateListBoxAsync();
            }
            finally
            {
                isTemplateOperationInProgress = false;
            }
        }
    }
}
