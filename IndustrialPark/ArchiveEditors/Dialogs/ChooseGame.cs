using HipHopFile;
using System;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors
{
    public partial class ChooseGame : Form
    {
        public ChooseGame()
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
                game = GameVersion.TSSM;
            else if (comboBoxAssetTypes.SelectedIndex == 1)
                game = GameVersion.Incredibles;
            else if (comboBoxAssetTypes.SelectedIndex == 2)
                game = GameVersion.ROTU;
            else if (comboBoxAssetTypes.SelectedIndex == 3)
                game = GameVersion.Ratatouille;

            buttonOK.Enabled = true;
        }

        private GameVersion game = GameVersion.TSSM;

        public static GameVersion? GetGame()
        {
            using (var dialog = new ChooseGame())
            {
                if (dialog.ShowDialog() == DialogResult.OK)
                    return dialog.game;
                return null;
            }
        }
    }
}
