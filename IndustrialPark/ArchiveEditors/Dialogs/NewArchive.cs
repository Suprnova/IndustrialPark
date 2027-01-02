using System;
using System.Windows.Forms;
using IndustrialPark.Other;

namespace IndustrialPark.ArchiveEditors.Dialogs
{
    public partial class NewArchive : Form
    {
        public static (Platform platform, GameVersion game, DateTime fileDate, string dateString, bool addDefaultAssets, bool autoLayers)? GetNewArchive(IWin32Window owner = null)
        {
            using NewArchive newArchive = new NewArchive();
            if (newArchive.ShowDialog(ModalOwnerResolver.Resolve(owner)) == DialogResult.OK)
                return (
                    newArchive.platform,
                    newArchive.game,
                    newArchive.dateTimePicker1.Value,
                    newArchive.textBoxPCRT.Text,
                    newArchive.checkBoxDefaultAssets.Checked,
                    newArchive.checkBoxAutoLayers.Checked
                );
            return null;
        }

        public static (Platform newPlatform, GameVersion newGame, DateTime fileDate, string dateString)? GetExistingArchive(Platform previousPlatform, GameVersion previousGame, int previousDate, string previousDateString, IWin32Window owner = null)
        {
            using NewArchive newArchive = new NewArchive(previousPlatform, previousGame, previousDate, previousDateString);
            if (newArchive.ShowDialog(ModalOwnerResolver.Resolve(owner)) == DialogResult.OK)
                return (
                    newArchive.platform,
                    newArchive.game,
                    newArchive.dateTimePicker1.Value,
                    newArchive.textBoxPCRT.Text
                );
            return null;
        }

        private NewArchive()
        {
            InitializeComponent();

            comboBoxGame.Items.Add("Scooby-Doo: Night Of 100 Frights");
            comboBoxGame.Items.Add("Spongebob Squarepants: Battle For Bikini Bottom");
            comboBoxGame.Items.Add("The SpongeBob SquarePants Movie");
            comboBoxGame.Items.Add("The Incredibles");
            comboBoxGame.Items.Add("Rise of the Underminer");
            comboBoxGame.Items.Add("Ratatouille Prototype");

            comboBoxPlatform.Items.Add("GameCube");
            comboBoxPlatform.Items.Add("Xbox / PC");
            comboBoxPlatform.Items.Add("Playstation 2");

            dateTimePicker1.MinDate = DateTime.MinValue;
            dateTimePicker1.MaxDate = DateTime.MaxValue;

            dateTimePicker1.Value = DateTime.Now;
        }

        private NewArchive(Platform previousPlatform, GameVersion previousGame, int previousDate, string previousDateString) : this()
        {
            checkBoxDefaultAssets.Visible = false;
            checkBoxAutoLayers.Visible = false;

            Text = "Convert Archive";
            buttonOK.Text = "Convert";

            switch (previousGame)
            {
                case GameVersion.N100F:
                    comboBoxGame.SelectedIndex = 0;
                    break;
                case GameVersion.BFBB:
                    comboBoxGame.SelectedIndex = 1;
                    break;
                case GameVersion.TSSM:
                    comboBoxGame.SelectedIndex = 2;
                    break;
                case GameVersion.Incredibles:
                    comboBoxGame.SelectedIndex = 3;
                    break;
                case GameVersion.ROTU:
                    comboBoxGame.SelectedIndex = 4;
                    break;
                case GameVersion.Ratatouille:
                    comboBoxGame.SelectedIndex = 5;
                    break;
            }

            switch (previousPlatform)
            {
                case Platform.PlayStation2:
                    comboBoxPlatform.SelectedIndex = 2;
                    break;
                case Platform.GameCube:
                    comboBoxPlatform.SelectedIndex = 0;
                    break;
                case Platform.Xbox:
                    comboBoxPlatform.SelectedIndex = 1;
                    break;
            }

            try
            {
                dateTimePicker1.Value = DateTimeOffset.FromUnixTimeSeconds(previousDate).UtcDateTime;
            }
            catch
            {
                dateTimePicker1.Value = new DateTime(1970, 1, 1).AddSeconds(previousDate);
            }

            textBoxPCRT.Text = previousDateString;
        }

        private void buttonOK_Click(object sender, EventArgs e)
        {
            DialogResult = DialogResult.OK;
            Close();
        }

        private GameVersion game;
        private Platform platform;

        private void comboBox_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (comboBoxGame.SelectedIndex == 0)
                game = GameVersion.N100F;
            else if (comboBoxGame.SelectedIndex == 1)
                game = GameVersion.BFBB;
            else if (comboBoxGame.SelectedIndex == 2)
                game = GameVersion.TSSM;
            else if (comboBoxGame.SelectedIndex == 3)
                game = GameVersion.Incredibles;
            else if (comboBoxGame.SelectedIndex == 4)
                game = GameVersion.ROTU;
            else if (comboBoxGame.SelectedIndex == 5)
                game = GameVersion.Ratatouille;

            if (comboBoxPlatform.SelectedIndex == 0)
                platform = Platform.GameCube;
            else if (comboBoxPlatform.SelectedIndex == 1)
                platform = Platform.Xbox;
            else if (comboBoxPlatform.SelectedIndex == 2)
                platform = Platform.PlayStation2;

            buttonOK.Enabled = comboBoxGame.SelectedIndex != -1 && comboBoxPlatform.SelectedIndex != -1;
        }

        private void dateTimePicker1_ValueChanged(object sender, EventArgs e)
        {
            textBoxPCRT.Text = dateTimePicker1.Value.ToString();
        }
    }
}
