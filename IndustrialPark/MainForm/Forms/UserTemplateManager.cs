using IndustrialPark.Archives;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;

namespace IndustrialPark
{
    public partial class UserTemplateManager : OwnerFocusForm
    {
        public static string UserTemplatesFolder => Path.Combine(MainForm.PathToUserFolder, "UserTemplates");

        public UserTemplateManager()
        {
            InitializeComponent();

            if (!Directory.Exists(UserTemplatesFolder))
                Directory.CreateDirectory(UserTemplatesFolder);

            UpdateListBox();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.WindowsShutDown)
                return;
            if (e.CloseReason == CloseReason.FormOwnerClosing)
                return;

            e.Cancel = true;
            Hide();
        }

        private void UpdateListBox()
        {
            listBoxTemplates.BeginUpdate();
            try
            {
                listBoxTemplates.Items.Clear();

                foreach (string s in Directory.GetFiles(UserTemplatesFolder))
                    listBoxTemplates.Items.Add(Path.GetFileName(s));
            }
            finally
            {
                listBoxTemplates.EndUpdate();
            }

            Program.MainForm.UpdateUserTemplateComboBox();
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

            Clipboard.SetText(File.ReadAllText(Path.Combine(UserTemplatesFolder, Path.GetFileName(templateName))));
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

            File.WriteAllText(
                Path.Combine(UserTemplatesFolder, templateName),
                JsonConvert.SerializeObject(clipboard, Formatting.None));

            UpdateListBox();
        }

        private void buttonDelete_Click(object sender, EventArgs e)
        {
            if (listBoxTemplates.SelectedItem is not string templateName)
                return;

            File.Delete(Path.Combine(UserTemplatesFolder, Path.GetFileName(templateName)));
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

                File.Move(
                    Path.Combine(UserTemplatesFolder, Path.GetFileName(currentName)),
                    Path.Combine(UserTemplatesFolder, sanitizedName));

                UpdateListBox();
            }
        }
    }
}
