using System;
using System.Windows.Forms;
using IndustrialPark.Other;

namespace IndustrialPark.ArchiveEditors.Dialogs
{
    public partial class ChoosePlatformDialog : Form
    {
        public ChoosePlatformDialog()
        {
            InitializeComponent();

            comboBoxAssetTypes.SelectedIndex = 0;
        }

        private void buttonOK_Click(object sender, EventArgs e)
        {
            Close();
        }

        private void comboBoxAssetTypes_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (comboBoxAssetTypes.SelectedIndex == 0)
                platform = Platform.GameCube;
            else if (comboBoxAssetTypes.SelectedIndex == 1)
                platform = Platform.Xbox;
            else if (comboBoxAssetTypes.SelectedIndex == 2)
                platform = Platform.PlayStation2;

            buttonOK.Enabled = true;
        }

        private Platform platform = Platform.GameCube;

        public static Platform? GetPlatform(IWin32Window owner = null)
        {
            using (var dialog = new ChoosePlatformDialog())
                if (dialog.ShowDialog(ModalOwnerResolver.Resolve(owner)) == DialogResult.OK)
                    return dialog.platform;
            return null;
        }
    }
}
