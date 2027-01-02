using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using IndustrialPark.Other;

namespace IndustrialPark.ArchiveEditors.Dialogs
{
    public partial class ChooseGame : Form
    {
        internal readonly record struct GameChoice(GameVersion Game, string DisplayName)
        {
            public override string ToString() => DisplayName;
        }

        internal static readonly IReadOnlyList<GameChoice> AllGames =
        [
            new(GameVersion.N100F, "Scooby-Doo! Night of 100 Frights"),
            new(GameVersion.BFBB, "SpongeBob SquarePants: Battle for Bikini Bottom"),
            new(GameVersion.TSSM, "The SpongeBob SquarePants Movie"),
            new(GameVersion.Incredibles, "The Incredibles"),
            new(GameVersion.ROTU, "The Incredibles: Rise of the Underminer"),
            new(GameVersion.Ratatouille, "Ratatouille Prototype")
        ];

        internal static IReadOnlyList<GameChoice> BuildChoices(IReadOnlyList<GameVersion> candidates)
        {
            if (candidates == null || candidates.Count == 0)
                return AllGames;

            var candidateSet = new HashSet<GameVersion>(candidates);
            var filtered = new List<GameChoice>(candidateSet.Count);
            foreach (var choice in AllGames)
            {
                if (candidateSet.Contains(choice.Game))
                    filtered.Add(choice);
            }

            return filtered.Count > 0 ? filtered : AllGames;
        }

        public ChooseGame() : this(null)
        {
        }

        public ChooseGame(IReadOnlyList<GameVersion> candidates)
        {
            InitializeComponent();

            foreach (var choice in BuildChoices(candidates))
                comboBoxAssetTypes.Items.Add(choice);

            if (comboBoxAssetTypes.Items.Count > 0)
                comboBoxAssetTypes.SelectedIndex = 0;
        }

        internal IReadOnlyList<GameVersion> DisplayedGames =>
            comboBoxAssetTypes.Items.OfType<GameChoice>().Select(c => c.Game).ToList();

        internal GameVersion SelectedGame => game;

        private void buttonOK_Click(object sender, EventArgs e)
        {
            Close();
        }

        private void comboBoxAssetTypes_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (comboBoxAssetTypes.SelectedItem is GameChoice choice)
            {
                game = choice.Game;
                buttonOK.Enabled = true;
            }
            else
            {
                buttonOK.Enabled = false;
            }
        }

        private GameVersion game = GameVersion.TSSM;

        public static GameVersion? GetGame(IReadOnlyList<GameVersion> candidates = null, IWin32Window owner = null)
        {
            using (var dialog = new ChooseGame(candidates))
            {
                if (dialog.ShowDialog(ModalOwnerResolver.Resolve(owner)) == DialogResult.OK)
                    return dialog.game;
                return null;
            }
        }
    }
}
