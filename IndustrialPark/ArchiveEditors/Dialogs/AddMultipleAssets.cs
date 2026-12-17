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
        private readonly GameVersion game;
        private readonly Platform platform;
        private readonly int normalClientHeight;

        public AddMultipleAssets() : this(GameVersion.BFBB, Platform.GameCube)
        {
        }

        public AddMultipleAssets(GameVersion game, Platform platform)
        {
            this.game = game;
            this.platform = platform;

            InitializeComponent();

            comboBoxAssetTypes.Items.AddRange(Enum.GetValues<AssetType>().OrderBy(f => f.ToString()).Cast<object>().ToArray());
            comboBoxAssetTypes.Items.Add(CustomOptionLabel);

            buttonOK.Enabled = false;
            normalClientHeight = ClientSize.Height;
        }

        internal sealed class AddMultipleAssetsState
        {
            private readonly List<string> sourceFileNames = [];
            private readonly List<string> assetNames = [];
            private readonly List<byte[]> assetData = [];

            public AssetType? AssetType { get; private set; }
            public IReadOnlyList<string> AssetNames => assetNames;
            public IReadOnlyList<byte[]> AssetData => assetData;
            public bool CanConfirm => assetNames.Count > 0;

            public static string FormatAssetName(string filePath, AssetType? assetType) =>
                assetType == global::EvilHop.Common.AssetType.Animation
                    ? Path.GetFileName(filePath)
                    : Path.GetFileNameWithoutExtension(filePath);

            public void AddFile(string filePath, byte[] data)
            {
                string fileName = Path.GetFileName(filePath);
                sourceFileNames.Add(fileName);
                assetNames.Add(FormatAssetName(fileName, AssetType));
                assetData.Add(data);
            }

            public void SetAssetType(AssetType? newAssetType)
            {
                AssetType = newAssetType;
                SyncAssetNames();
            }

            public bool RemoveAt(int index)
            {
                if (index < 0 || index >= sourceFileNames.Count)
                    return false;

                sourceFileNames.RemoveAt(index);
                assetNames.RemoveAt(index);
                assetData.RemoveAt(index);
                return true;
            }

            private void SyncAssetNames()
            {
                assetNames.Clear();
                foreach (string fileName in sourceFileNames)
                    assetNames.Add(FormatAssetName(fileName, AssetType));
            }
        }

        private readonly AddMultipleAssetsState state = new();
        bool isCustomType = false;
        AssetFlags assetFlags = AssetFlags.None;

        private void buttonImportRawData_Click(object sender, EventArgs e)
        {
            using OpenFileDialog openFileDialog = new OpenFileDialog() { Multiselect = true };

            if (openFileDialog.ShowDialog() == DialogResult.OK)
            {
                foreach (string s in openFileDialog.FileNames)
                    state.AddFile(s, File.ReadAllBytes(s));

                UpdateListBox();
            }
        }

        private void UpdateListBox()
        {
            listBox1.BeginUpdate();
            try
            {
                listBox1.Items.Clear();

                foreach (string s in state.AssetNames)
                    listBox1.Items.Add(s);
            }
            finally
            {
                listBox1.EndUpdate();
            }

            buttonOK.Enabled = state.CanConfirm;
        }

        private void comboBoxAssetTypes_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (comboBoxAssetTypes.SelectedItem is AssetType selectedType)
            {
                state.SetAssetType(selectedType);
                isCustomType = false;
                assetFlags = AssetService.AssetFlagsFromAssetType(selectedType, game, platform);
            }
            else
            {
                state.SetAssetType(null);
                isCustomType = true;
                assetFlags = AssetFlags.None;
            }

            customTypeGroup.Visible = isCustomType;
            ClientSize = new System.Drawing.Size(ClientSize.Width, normalClientHeight + (isCustomType ? customTypeGroup.Height + 7 : 0));
            label1.Visible = assetFlags == AssetFlags.None;
            UpdateListBox();
        }

        private void listBox1_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Delete && state.RemoveAt(listBox1.SelectedIndex))
                UpdateListBox();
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
                : state.AssetType ?? AssetType.SimpleObject;
            List<AssetRecord> records = new List<AssetRecord>();
            for (int i = 0; i < state.AssetNames.Count; i++)
            {
                records.Add(new AssetRecord(
                    state.AssetNames[i],
                    resolvedType,
                    assetFlags,
                    state.AssetData[i],
                    game,
                    platform,
                    customAssetTypeCode: isCustomType ? customTypeText.Text : null));
            }
            return records;
        }

        public static (List<AssetRecord> Records, bool overwrite) GetAssets(GameVersion game, Platform platform)
        {
            using AddMultipleAssets a = new AddMultipleAssets(game, platform);
            DialogResult d = a.ShowDialog();
            if (d == DialogResult.OK)
            {
                return (a.BuildRecords(game, platform), a.checkBoxOverwrite.Checked);
            }
            return (null, false);
        }
    }
}
