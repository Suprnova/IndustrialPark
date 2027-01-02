using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using IndustrialPark.Other;
using IndustrialPark.ArchiveEditors.Other;
using IndustrialPark.MainWindow.Forms;

namespace IndustrialPark.ArchiveEditors.Dialogs
{
    public partial class LinkEditor : Form
    {
        private readonly uint thisAssetID;
        private readonly LinkType linkType;
        private readonly LinkEditorState state = new();
        private readonly GameVersion game;
        private readonly Color bgColor;
        private readonly Dictionary<TextBox, (Color ForeColor, string ToolTip)> referenceDefaults = [];
        private bool ProgramIsChangingStuff;
        private bool ListBoxShouldUpdate = true;

        internal static Type GetEventEnumType(GameVersion game) =>
            LinkEditorAutocompleteCache.GetEventEnumType(game);

        internal static (object[] Values, AutoCompleteStringCollection AutoComplete) GetEventEnumCache(GameVersion game) =>
            LinkEditorAutocompleteCache.GetEventEnumCache(game);

        internal static void InvalidateAutocompleteCache() =>
            LinkEditorAutocompleteCache.InvalidateAutocompleteCache();

        internal static void DetachAutocompleteCache() =>
            LinkEditorAutocompleteCache.DetachAutocompleteCache();

        internal static (AutoCompleteStringCollection Objects, AutoCompleteStringCollection All) GetAutocompleteSources() =>
            LinkEditorAutocompleteCache.GetAutocompleteSources();

        internal static AssetID ParseAssetID(string assetName) =>
            LinkEditorCoordinator.ParseAssetID(assetName);

        internal static int ParseLinkFlags(string text) =>
            LinkEditorCoordinator.ParseLinkFlags(text);

        internal static float ParseLinkFloatParameter(string text) =>
            LinkEditorCoordinator.ParseLinkFloatParameter(text);

        internal static void NormalizePastedLink(Link link, GameVersion game, LinkType linkType) =>
            LinkEditorCoordinator.NormalizePastedLink(link, game, linkType);

        private LinkEditor(GameVersion game, Link[] events, LinkType linkType, uint thisAssetID)
        {
            InitializeComponent();

            this.thisAssetID = thisAssetID;
            this.linkType = linkType;
            this.game = game;

            bgColor = textBoxTargetAsset.BackColor;
            foreach (TextBox textBox in new[] { textBoxTargetAsset, textBoxArgumentAsset, textBoxSourceCheckOrFlags,
                textBox1, textBox2, textBox3, textBox4 })
                referenceDefaults.Add(textBox, (textBox.ForeColor, toolTip1.GetToolTip(textBox)));

            groupBoxEventData.Enabled = false;

            var (sourceObjects, sourceAll) = GetAutocompleteSources();

            textBoxTargetAsset.AutoCompleteSource = AutoCompleteSource.CustomSource;
            textBoxTargetAsset.AutoCompleteCustomSource = sourceObjects;
            textBoxTargetAsset.AutoCompleteMode = AutoCompleteMode.Suggest;
            textBoxArgumentAsset.AutoCompleteSource = AutoCompleteSource.CustomSource;
            textBoxArgumentAsset.AutoCompleteCustomSource = sourceAll;
            textBoxArgumentAsset.AutoCompleteMode = AutoCompleteMode.Suggest;
            textBoxSourceCheckOrFlags.AutoCompleteSource = AutoCompleteSource.CustomSource;
            textBoxSourceCheckOrFlags.AutoCompleteCustomSource = sourceObjects;
            textBoxSourceCheckOrFlags.AutoCompleteMode = AutoCompleteMode.Suggest;

            numericUpDownTime.Minimum = decimal.MinValue;
            numericUpDownTime.Maximum = decimal.MaxValue;

            LinkEditorLayoutConfig layout = LinkEditorCoordinator.GetLayoutConfig(linkType);
            if (layout.SourceEventLabel != null)
                groupBoxSourceEvent.Text = layout.SourceEventLabel;
            if (layout.SourceCheckOrFlagsLabel != null)
                groupBoxSourceCheckOrFlags.Text = layout.SourceCheckOrFlagsLabel;
            groupBoxSourceCheckOrFlags.Visible = layout.ShowSourceCheckOrFlags;
            enabledcheckBox.Visible = layout.ShowEnabledCheckBox;
            numericUpDownTime.Visible = layout.ShowTimeNumeric;
            comboRecieveEvent.Visible = layout.ShowReceiveEventCombo;

            var (eventValues, eventAutoCompleteCollection) = GetEventEnumCache(game);

            comboRecieveEvent.BeginUpdate();
            try
            {
                comboRecieveEvent.Items.AddRange(eventValues);
            }
            finally
            {
                comboRecieveEvent.EndUpdate();
            }

            comboSendEvent.BeginUpdate();
            try
            {
                comboSendEvent.Items.AddRange(eventValues);
            }
            finally
            {
                comboSendEvent.EndUpdate();
            }

            comboRecieveEvent.AutoCompleteCustomSource = eventAutoCompleteCollection;
            comboRecieveEvent.AutoCompleteMode = AutoCompleteMode.Suggest;
            comboRecieveEvent.AutoCompleteSource = AutoCompleteSource.CustomSource;
            comboSendEvent.AutoCompleteCustomSource = eventAutoCompleteCollection;
            comboSendEvent.AutoCompleteMode = AutoCompleteMode.Suggest;
            comboSendEvent.AutoCompleteSource = AutoCompleteSource.CustomSource;

            if (events.Length > 0)
            {
                var clonedLinks = new Link[events.Length];
                for (int i = 0; i < events.Length; i++)
                {
                    clonedLinks[i] = events[i].Clone();
                    state.Links.Add(clonedLinks[i]);
                }

                listBoxLinks.BeginUpdate();
                try
                {
                    listBoxLinks.Items.AddRange(clonedLinks);
                }
                finally
                {
                    listBoxLinks.EndUpdate();
                }
            }

            Activated += (_, _) => UpdateReferenceColors();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            textBoxTargetAsset.AutoCompleteCustomSource = null;
            textBoxArgumentAsset.AutoCompleteCustomSource = null;
            textBoxSourceCheckOrFlags.AutoCompleteCustomSource = null;
            comboRecieveEvent.AutoCompleteCustomSource = null;
            comboSendEvent.AutoCompleteCustomSource = null;
            base.OnFormClosed(e);
        }

        public static Link[] GetLinks(GameVersion game, Link[] links, LinkType linkType, uint thisAssetID, IWin32Window owner = null)
        {
            using LinkEditor linkEditor = new LinkEditor(game, links, linkType, thisAssetID);
            if (linkEditor.ShowDialog(ModalOwnerResolver.Resolve(owner)) == DialogResult.OK)
                return LinkEditorCoordinator.FinalizeLinks(linkEditor.listBoxLinks.Items.Cast<Link>(), linkType);

            return null;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            AcceptButton = (keyData == Keys.Enter && ActiveControl is ComboBox or TextBox) ? null : buttonOK;
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private UiMutationScope BeginUiMutation() => UiMutationScope.Enter(ref ProgramIsChangingStuff);

        private string GetAssetName(AssetID assetID) => HexUIntTypeConverter.StringFromAssetID(assetID);

        private AssetID GetAssetID(string assetName) => ParseAssetID(assetName);

        private void buttonAdd_Click(object sender, EventArgs e)
        {
            bool prevShouldUpdate = ListBoxShouldUpdate;
            ListBoxShouldUpdate = false;
            listBoxLinks.BeginUpdate();
            try
            {
                var newLink = LinkEditorCoordinator.CreateDefaultLink(game, linkType);
                state.Links.Add(newLink);
                listBoxLinks.Items.Add(newLink);
                listBoxLinks.SelectedIndices.Clear();
                listBoxLinks.SelectedIndex = listBoxLinks.Items.Count - 1;
            }
            finally
            {
                listBoxLinks.EndUpdate();
                ListBoxShouldUpdate = prevShouldUpdate;
            }

            listBoxEvents_SelectedIndexChanged(sender, e);
        }

        private void buttonRemove_Click(object sender, EventArgs e)
        {
            if (listBoxLinks.SelectedIndices.Count == 0)
                return;

            int prev = listBoxLinks.SelectedIndex;
            IReadOnlyList<int> indices = state.GetSortedSelectionIndices(listBoxLinks.SelectedIndices.Cast<int>());

            bool prevShouldUpdate = ListBoxShouldUpdate;
            ListBoxShouldUpdate = false;
            listBoxLinks.BeginUpdate();
            try
            {
                for (int i = indices.Count - 1; i >= 0; i--)
                {
                    state.Links.RemoveAt(indices[i]);
                    listBoxLinks.Items.RemoveAt(indices[i]);
                }

                listBoxLinks.SelectedIndices.Clear();
                int nextIndex = Math.Min(prev - 1, listBoxLinks.Items.Count - 1);
                if (nextIndex >= 0)
                    listBoxLinks.SelectedIndex = nextIndex;
            }
            finally
            {
                listBoxLinks.EndUpdate();
                ListBoxShouldUpdate = prevShouldUpdate;
            }

            listBoxEvents_SelectedIndexChanged(sender, e);
        }

        private void buttonCopy_Click(object sender, EventArgs e)
        {
            if (listBoxLinks.SelectedItems.Count == 0)
                return;

            var selectedLinks = new List<Link>();
            foreach (var l in listBoxLinks.SelectedItems)
                selectedLinks.Add((Link)l);

            string serialized = LinkEditorCoordinator.SerializeLinks(selectedLinks);
            if (!ShellAndClipboardHelper.TrySetClipboardText(serialized, out string errorMessage))
                MessageBox.Show(ModalOwnerResolver.Resolve(this), "Unable to copy links: " + errorMessage);
        }

        private void buttonPaste_Click(object sender, EventArgs e)
        {
            try
            {
                var links = LinkEditorCoordinator.DeserializeAndNormalizeLinks(Clipboard.GetText(), game, linkType);

                bool prevShouldUpdate = ListBoxShouldUpdate;
                ListBoxShouldUpdate = false;
                listBoxLinks.BeginUpdate();
                try
                {
                    listBoxLinks.SelectedIndices.Clear();
                    if (links.Count > 0)
                    {
                        int startIndex = listBoxLinks.Items.Count;
                        foreach (var link in links)
                            state.Links.Add(link);
                        listBoxLinks.Items.AddRange(links.Cast<object>().ToArray());
                        for (int i = startIndex; i < listBoxLinks.Items.Count; i++)
                            listBoxLinks.SetSelected(i, true);
                    }
                }
                finally
                {
                    listBoxLinks.EndUpdate();
                    ListBoxShouldUpdate = prevShouldUpdate;
                }

                listBoxEvents_SelectedIndexChanged(sender, e);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ModalOwnerResolver.Resolve(this), "Unable to paste links: " + ex.Message + ". Are you sure you have links copied?");
            }
        }

        private void listBoxEvents_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (ListBoxShouldUpdate)
            {
                state.ClearFieldErrors();

                if (listBoxLinks.SelectedItems.Count == 1)
                {
                    if (!groupBoxEventData.Enabled)
                        groupBoxEventData.Enabled = true;

                    using (BeginUiMutation())
                    {
                        Link assetEvent = (Link)listBoxLinks.Items[listBoxLinks.SelectedIndex];
                        comboRecieveEvent.SelectedIndex = LinkEditorState.ClampEventIndex(assetEvent.EventReceiveID, comboRecieveEvent.Items.Count);
                        comboSendEvent.SelectedIndex = LinkEditorState.ClampEventIndex(assetEvent.EventSendID, comboSendEvent.Items.Count);

                        textBoxTargetAsset.Text = GetAssetName(assetEvent.TargetAsset);
                        textBoxArgumentAsset.Text = GetAssetName(assetEvent.ArgumentAsset);

                        if (linkType == LinkType.Progress)
                            textBoxSourceCheckOrFlags.Text = assetEvent.Flags.ToString(CultureInfo.InvariantCulture);
                        else if (linkType == LinkType.TimedRotu)
                            enabledcheckBox.Checked = assetEvent.Enabled;
                        else if (linkType == LinkType.Normal)
                            textBoxSourceCheckOrFlags.Text = GetAssetName(assetEvent.SourceCheckAsset);
                        else
                            textBoxSourceCheckOrFlags.Text = "";

                        numericUpDownTime.Value = LinkEditorState.ClampTimeValue(assetEvent.Time, numericUpDownTime.Minimum, numericUpDownTime.Maximum);

                        checkBoxHex.Checked = LinkEditorCoordinator.ShouldUseHexParameters(assetEvent, GetAssetName);
                        checkBoxHex_CheckedChanged(null, null);
                    }

                    UpdateReferenceColors();
                }
                else if (listBoxLinks.SelectedItems.Count == 0)
                {
                    groupBoxEventData.Enabled = false;
                }
            }
        }

        private void buttonArrowUp_Click(object sender, EventArgs e)
        {
            if (listBoxLinks.SelectedItems.Count == 1)
            {
                int previndex = listBoxLinks.SelectedIndex;
                LinkReorderResult result = state.MoveUp([previndex]);

                if (result.Changed)
                {
                    listBoxLinks.Items[previndex - 1] = state.Links[previndex - 1];
                    listBoxLinks.Items[previndex] = state.Links[previndex];
                }

                if (result.NewSelectedIndex >= 0)
                {
                    listBoxLinks.SelectedIndices.Clear();
                    listBoxLinks.SelectedIndex = result.NewSelectedIndex;
                }
            }
        }

        private void buttonArrowDown_Click(object sender, EventArgs e)
        {
            if (listBoxLinks.SelectedItems.Count == 1)
            {
                int previndex = listBoxLinks.SelectedIndex;
                LinkReorderResult result = state.MoveDown([previndex]);

                if (result.Changed)
                {
                    listBoxLinks.Items[previndex + 1] = state.Links[previndex + 1];
                    listBoxLinks.Items[previndex] = state.Links[previndex];
                }

                if (result.NewSelectedIndex >= 0)
                {
                    listBoxLinks.SelectedIndices.Clear();
                    listBoxLinks.SelectedIndex = result.NewSelectedIndex;
                }
            }
        }

        private Control GetControlForField(LinkEditorField field) => field switch
        {
            LinkEditorField.Time => numericUpDownTime,
            LinkEditorField.TargetAsset => textBoxTargetAsset,
            LinkEditorField.ArgumentAsset => textBoxArgumentAsset,
            LinkEditorField.SourceCheckOrFlags => textBoxSourceCheckOrFlags,
            LinkEditorField.Parameter1 => textBox1,
            LinkEditorField.Parameter2 => textBox2,
            LinkEditorField.Parameter3 => textBox3,
            LinkEditorField.Parameter4 => textBox4,
            _ => null,
        };

        private void buttonCancel_Click(object sender, EventArgs e) => Close();

        private void buttonOK_Click(object sender, EventArgs e)
        {
            if (state.TryGetFirstInvalidField(out LinkEditorField invalidField))
            {
                DialogResult = DialogResult.None;
                GetControlForField(invalidField)?.Focus();
                return;
            }

            DialogResult = DialogResult.OK;
            Close();
        }

        private void SetListBoxUpdate()
        {
            bool prevShouldUpdate = ListBoxShouldUpdate;
            ListBoxShouldUpdate = false;
            listBoxLinks.BeginUpdate();
            try
            {
                IReadOnlyList<int> indices = state.GetSortedSelectionIndices(listBoxLinks.SelectedIndices.Cast<int>());

                listBoxLinks.SelectedIndices.Clear();

                foreach (int i in indices)
                    listBoxLinks.Items[i] = state.Links[i];

                foreach (int i in indices)
                    listBoxLinks.SetSelected(i, true);
            }
            finally
            {
                listBoxLinks.EndUpdate();
                ListBoxShouldUpdate = prevShouldUpdate;
            }
        }

        private void button1_Click(object sender, EventArgs e)
        {
            if (!ShellAndClipboardHelper.TryOpenFileWithShell(AboutBox.WikiLink + "Events", out string launchError))
                MessageBox.Show(ModalOwnerResolver.Resolve(this), $"Unable to open Events wiki link: {launchError}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        private void buttonTargetSelf_Click(object sender, EventArgs e)
        {
            textBoxTargetAsset.Text = GetAssetName(thisAssetID);
        }

        private void buttonTargetPlus1_Click(object sender, EventArgs e)
        {
            if (LinkEditorCoordinator.TryIncrementSequenceName(textBoxTargetAsset.Text, out string incremented))
                textBoxTargetAsset.Text = incremented;
            else
                MessageBox.Show(ModalOwnerResolver.Resolve(this), "Unable to find sequence number in asset name");
        }

        private void comboBox_KeyDown(object sender, KeyEventArgs e)
        {
            // Prevent buggy behaviour where autocomplete box and 
            // dropdown appear at the same time (Thanks Double H)
            var cmb = (ComboBox)sender;
            cmb.DroppedDown = false;
        }
    }
}
