using IndustrialPark.Archives;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors
{
    public partial class AddMultipleAssets : Form
    {
        private const string CustomOptionLabel = "Custom";
        private readonly int normalClientHeight;

        public AddMultipleAssets()
        {
            InitializeComponent();

            comboBoxAssetTypes.Items.AddRange(Enum.GetValues<AssetType>().OrderBy(f => f.ToString()).Cast<object>().ToArray());
            comboBoxAssetTypes.Items.Add(CustomOptionLabel);

            buttonOK.Enabled = false;
            normalClientHeight = ClientSize.Height;
        }

        AssetType? assetType = null;
        bool isCustomType = false;
        AssetFlags assetFlags = AssetFlags.None;
        List<string> assetNames = new List<string>();
        List<byte[]> assetData = new List<byte[]>();

        private void buttonImportRawData_Click(object sender, EventArgs e)
        {
            OpenFileDialog openFileDialog = new OpenFileDialog() { Multiselect = true };

            if (openFileDialog.ShowDialog() == DialogResult.OK)
            {
                foreach (string s in openFileDialog.FileNames)
                {
                    // If importing 'Animation' type files keep the extension ".anm"
                    if (assetType == AssetType.Animation)
                    {
                        assetNames.Add(Path.GetFileName(s));
                    }
                    else
                    {
                        assetNames.Add(Path.GetFileNameWithoutExtension(s));
                    }
                    
                    assetData.Add(File.ReadAllBytes(s));
                }
                buttonOK.Enabled = true;
                UpdateListBox();
            }
        }

        private void UpdateListBox()
        {
            listBox1.Items.Clear();

            foreach (string s in assetNames)
                // If importing 'Animation' type files keep the extension ".anm"
                if (assetType == AssetType.Animation)
                {
                    listBox1.Items.Add(Path.GetFileName(s));
                }
                else
                {
                    listBox1.Items.Add(Path.GetFileNameWithoutExtension(s));
                }
        }

        private void comboBoxAssetTypes_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (comboBoxAssetTypes.SelectedItem is AssetType selectedType)
            {
                assetType = selectedType;
                isCustomType = false;
                assetFlags = AssetService.AssetFlagsFromAssetType(selectedType);
            }
            else
            {
                assetType = null;
                isCustomType = true;
                assetFlags = AssetFlags.None;
            }

            customTypeGroup.Visible = isCustomType;
            ClientSize = new System.Drawing.Size(ClientSize.Width, normalClientHeight + (isCustomType ? customTypeGroup.Height + 7 : 0));
            label1.Visible = assetFlags == AssetFlags.None;
        }

        private void listBox1_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Delete && listBox1.SelectedIndex >= 0 && listBox1.SelectedIndex < listBox1.Items.Count)
            {
                assetNames.RemoveAt(listBox1.SelectedIndex);
                assetData.RemoveAt(listBox1.SelectedIndex);

                UpdateListBox();
            }
        }

        private void buttonOK_Click(object sender, EventArgs e)
        {
            if (isCustomType && !AssetHeader.IsValidCustomTypeCode(customTypeText.Text))
            {
                MessageBox.Show("Enter a custom asset type code of 1 to 4 single byte characters.", "Invalid custom type", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                DialogResult = DialogResult.None;
                return;
            }
            Close();
        }

        private List<AssetRecord> BuildRecords(GameVersion game, Platform platform)
        {
            var resolvedType = isCustomType
                ? EvilHopExtensions.AssetTypeFromCode(customTypeText.Text)
                : assetType ?? AssetType.SimpleObject;
            List<AssetRecord> records = new List<AssetRecord>();
            for (int i = 0; i < assetNames.Count; i++)
            {
                records.Add(new AssetRecord(
                    assetNames[i],
                    resolvedType,
                    assetFlags,
                    assetData[i],
                    game,
                    platform,
                    customAssetTypeCode: isCustomType ? customTypeText.Text : null));
            }
            return records;
        }

        public static (List<AssetRecord> Records, bool overwrite) GetAssets(GameVersion game, Platform platform)
        {
            AddMultipleAssets a = new AddMultipleAssets();
            DialogResult d = a.ShowDialog();
            if (d == DialogResult.OK)
            {
                return (a.BuildRecords(game, platform), a.checkBoxOverwrite.Checked);
            }
            return (null, false);
        }
    }
}
