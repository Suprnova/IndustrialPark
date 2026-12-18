using IndustrialPark.Archives;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security;
using System.Threading;
using System.Windows.Forms;

namespace IndustrialPark
{
    public partial class UserTemplateManager : OwnerFocusForm
    {
        public static string UserTemplatesFolder => Path.Combine(MainForm.PathToUserFolder, "UserTemplates");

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

                string[] names = Directory.GetFiles(folderPath)
                    .Select(Path.GetFileName)
                    .Where(name => !string.IsNullOrEmpty(name))
                    .ToArray();
                return TemplateIoResult<string[]>.Ok(names);
            }
            catch (Exception ex) when (IsTemplateIoException(ex))
            {
                return TemplateIoResult<string[]>.Fail($"Unable to list user templates in \"{folderPath}\": {ex.Message}");
            }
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

            TryEnsureTemplatesDirectory(UserTemplatesFolder);
            UpdateListBox(showErrors: false);
        }

        protected override bool HideOnUserClose => true;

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

        private void UpdateListBox(bool showErrors = true)
        {
            var listResult = TryListTemplateNames(UserTemplatesFolder);

            listBoxTemplates.BeginUpdate();
            try
            {
                listBoxTemplates.Items.Clear();

                if (listResult.Success)
                {
                    foreach (string fileName in listResult.Value)
                        listBoxTemplates.Items.Add(fileName);
                }
            }
            finally
            {
                listBoxTemplates.EndUpdate();
            }

            if (!listResult.Success && showErrors && !IsDisposed && !Disposing)
                MessageBox.Show(listResult.ErrorMessage, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);

            var mainForm = Program.MainForm;
            if (mainForm != null && !mainForm.IsDisposed && !mainForm.Disposing)
                mainForm.UpdateUserTemplateComboBox();
        }

        private void listBox1_KeyDown(object sender, KeyEventArgs e)
        {
            if ((listBoxTemplates.SelectedItem != null) && (e.KeyCode == Keys.Delete))
                buttonDelete_Click(sender, e);
        }

        private static readonly char[] ExtraInvalidFileNameChars = ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];
        private const int MaxTemplateFileNameLength = 200;

        internal static string SanitizeTemplateFileName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return string.Empty;

            var invalidChars = new HashSet<char>(Path.GetInvalidFileNameChars());
            foreach (char c in ExtraInvalidFileNameChars)
                invalidChars.Add(c);

            var chars = new char[name.Length];
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                chars[i] = (c < 32 || invalidChars.Contains(c)) ? '_' : c;
            }

            string sanitized = new string(chars).Trim().TrimEnd('.');
            while (sanitized.Contains("..", StringComparison.Ordinal))
                sanitized = sanitized.Replace("..", "_", StringComparison.Ordinal);

            sanitized = sanitized.Trim().TrimEnd('.');
            if (sanitized.Length > MaxTemplateFileNameLength)
                sanitized = sanitized[..MaxTemplateFileNameLength].TrimEnd(' ', '.');

            return sanitized;
        }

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

        private void buttonCopy_Click(object sender, EventArgs e)
        {
            if (listBoxTemplates.SelectedItem is not string templateName)
                return;

            var readResult = TryReadTemplateText(UserTemplatesFolder, templateName);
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

        private void buttonPaste_Click(object sender, EventArgs e)
        {
            List<AssetClipboard> clipboard;

            try
            {
                clipboard = JsonConvert.DeserializeObject<List<AssetClipboard>>(Clipboard.GetText());
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error pasting objects from clipboard: " + ex.Message + ". Are you sure you have assets copied?");
                return;
            }

            if (clipboard == null || clipboard.Count == 0)
            {
                MessageBox.Show("Error pasting objects from clipboard: clipboard does not contain any valid assets.");
                return;
            }

            string templateName = BuildTemplateFileName(clipboard);
            if (string.IsNullOrEmpty(templateName))
            {
                MessageBox.Show("Error pasting objects from clipboard: clipboard does not contain any valid assets.");
                return;
            }

            var writeResult = TryWriteTemplateText(
                UserTemplatesFolder,
                templateName,
                JsonConvert.SerializeObject(clipboard, Formatting.None));
            if (!writeResult.Success)
            {
                MessageBox.Show(writeResult.ErrorMessage, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            UpdateListBox();
        }

        private void buttonDelete_Click(object sender, EventArgs e)
        {
            if (listBoxTemplates.SelectedItem is not string templateName)
                return;

            var deleteResult = TryDeleteTemplate(UserTemplatesFolder, templateName);
            if (!deleteResult.Success)
            {
                MessageBox.Show(deleteResult.ErrorMessage, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            UpdateListBox();
        }

        private void listBoxTemplates_MouseDoubleClick(object sender, MouseEventArgs e)
        {
            buttonRename_Click(null, null);
        }

        private void buttonRename_Click(object sender, EventArgs e)
        {
            if (listBoxTemplates.SelectedItem is not string currentName)
                return;

            string newName = EditName.GetName(currentName, "Template Name", out bool okED);

            if (okED)
            {
                string sanitizedName = SanitizeTemplateFileName(newName);
                if (string.IsNullOrEmpty(sanitizedName))
                {
                    MessageBox.Show("Invalid template name.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                if (string.Equals(currentName, sanitizedName, StringComparison.Ordinal))
                    return;

                var renameResult = TryRenameTemplate(UserTemplatesFolder, currentName, sanitizedName);
                if (!renameResult.Success)
                {
                    MessageBox.Show(renameResult.ErrorMessage, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                UpdateListBox();
            }
        }
    }
}
