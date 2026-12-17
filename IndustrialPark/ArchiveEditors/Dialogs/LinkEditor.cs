using IndustrialPark.Assets;
using Newtonsoft.Json;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors
{
    public partial class LinkEditor : Form
    {
        private readonly uint thisAssetID;
        private readonly LinkType linkType;
        private GameVersion game;

        private static readonly ConcurrentDictionary<Type, (object[] Values, AutoCompleteStringCollection AutoComplete)> cachedEventEnums = new();

        internal static Type GetEventEnumType(GameVersion game) =>
            game == GameVersion.N100F ? typeof(EventScooby) :
            game == GameVersion.BFBB ? typeof(EventBFBB) :
            game.IsIncrediblesOrTssm() ? typeof(EventTSSM) :
            game == GameVersion.ROTU ? typeof(EventROTU) :
            typeof(EventRatProto);

        internal static (object[] Values, AutoCompleteStringCollection AutoComplete) GetEventEnumCache(GameVersion game)
        {
            Type enumType = GetEventEnumType(game);
            return cachedEventEnums.GetOrAdd(enumType, static type =>
            {
                Array rawValues = Enum.GetValues(type);
                var values = new object[rawValues.Length];
                var names = new string[rawValues.Length];
                for (int i = 0; i < rawValues.Length; i++)
                {
                    object value = rawValues.GetValue(i);
                    values[i] = value;
                    names[i] = value.ToString();
                }

                var autoComplete = new AutoCompleteStringCollection();
                if (names.Length > 0)
                    autoComplete.AddRange(names);

                return (values, autoComplete);
            });
        }

        private static AutoCompleteStringCollection cachedSourceObjects;
        private static AutoCompleteStringCollection cachedSourceAll;
        private static bool autocompleteCacheValid = false;
        private static bool autocompleteCacheLegacy = false;
        private static ArchiveEditorManager subscribedArchiveManager;
        private static bool applicationExitSubscribed = false;

        internal static void InvalidateAutocompleteCache()
        {
            autocompleteCacheValid = false;
            cachedSourceObjects = null;
            cachedSourceAll = null;
        }

        internal static void DetachAutocompleteCache()
        {
            if (subscribedArchiveManager != null)
            {
                subscribedArchiveManager.AssetReferencesChanged -= InvalidateAutocompleteCache;
                subscribedArchiveManager = null;
            }

            if (applicationExitSubscribed)
            {
                Application.ApplicationExit -= OnApplicationExit;
                applicationExitSubscribed = false;
            }

            InvalidateAutocompleteCache();
        }

        private static void OnApplicationExit(object sender, EventArgs e) => DetachAutocompleteCache();

        internal static (AutoCompleteStringCollection Objects, AutoCompleteStringCollection All) GetAutocompleteSources()
        {
            var currentManager = Program.ArchiveManager;
            if (!ReferenceEquals(subscribedArchiveManager, currentManager))
            {
                if (subscribedArchiveManager != null)
                    subscribedArchiveManager.AssetReferencesChanged -= InvalidateAutocompleteCache;

                subscribedArchiveManager = currentManager;

                if (subscribedArchiveManager != null)
                {
                    subscribedArchiveManager.AssetReferencesChanged += InvalidateAutocompleteCache;
                    if (!applicationExitSubscribed)
                    {
                        Application.ApplicationExit += OnApplicationExit;
                        applicationExitSubscribed = true;
                    }
                }

                InvalidateAutocompleteCache();
            }

            bool legacy = HexUIntTypeConverter.Legacy;
            var objects = cachedSourceObjects;
            var all = cachedSourceAll;
            if (!autocompleteCacheValid || autocompleteCacheLegacy != legacy || objects == null || all == null)
            {
                var sourceObjects = new AutoCompleteStringCollection();
                var sourceAll = new AutoCompleteStringCollection();

                if (!legacy && currentManager != null)
                {
                    var objectNames = new List<string>();
                    var allNames = new List<string>();

                    foreach (ArchiveEditor ae in currentManager.ArchiveEditors)
                    {
                        foreach (Asset a in ae.archive?.Assets ?? [])
                        {
                            allNames.Add(a.assetName);

                            if (a is BaseAsset)
                                objectNames.Add(a.assetName);
                        }
                    }

                    if (objectNames.Count > 0)
                        sourceObjects.AddRange(objectNames.ToArray());
                    if (allNames.Count > 0)
                        sourceAll.AddRange(allNames.ToArray());
                }

                cachedSourceObjects = sourceObjects;
                cachedSourceAll = sourceAll;
                autocompleteCacheLegacy = legacy;
                autocompleteCacheValid = true;
                return (sourceObjects, sourceAll);
            }

            return (objects, all);
        }

        private LinkEditor(GameVersion game, Link[] events, LinkType linkType, uint thisAssetID)
        {
            InitializeComponent();

            this.thisAssetID = thisAssetID;
            this.linkType = linkType;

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

            if (linkType != LinkType.Normal)
            {
                if (linkType == LinkType.Timed)
                {
                    groupBoxSourceEvent.Text = "Time";
                    groupBoxSourceCheckOrFlags.Visible = false;
                }
                else if (linkType == LinkType.TimedRotu)
                {
                    groupBoxSourceEvent.Text = "Time";
                    groupBoxSourceCheckOrFlags.Visible = false;
                    enabledcheckBox.Visible = true;
                }
                else if (linkType == LinkType.Progress)
                {
                    groupBoxSourceEvent.Text = "Percent";
                    groupBoxSourceCheckOrFlags.Text = "Flags";
                }

                numericUpDownTime.Visible = true;
                comboRecieveEvent.Visible = false;
            }

            this.game = game;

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
                var clonedLinks = new object[events.Length];
                for (int i = 0; i < events.Length; i++)
                    clonedLinks[i] = events[i].Clone();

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

        public static Link[] GetLinks(GameVersion game, Link[] links, LinkType linkType, uint thisAssetID)
        {
            using LinkEditor linkEditor = new LinkEditor(game, links, linkType, thisAssetID);
            if (linkEditor.ShowDialog() == DialogResult.OK)
            {
                var newLinks = linkEditor.listBoxLinks.Items.Cast<Link>();

                if (linkType == LinkType.Timed || linkType == LinkType.TimedRotu)
                    return newLinks.OrderBy(link=>link.Time).ToArray();
                return newLinks.ToArray();
            }

            return null;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            AcceptButton = (keyData == Keys.Enter && ActiveControl is ComboBox or TextBox) ? null : buttonOK;
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private readonly Color bgColor;
        private readonly Dictionary<TextBox, (Color ForeColor, string ToolTip)> referenceDefaults = [];
        private bool ProgramIsChangingStuff = false;
        private UiMutationScope BeginUiMutation() => UiMutationScope.Enter(ref ProgramIsChangingStuff);
        private bool ListBoxShouldUpdate = true;

        private void UpdateReferenceColors()
        {
            if (listBoxLinks.SelectedItems.Count == 0)
                return;
            UpdateReferenceColor(textBoxTargetAsset);
            UpdateReferenceColor(textBoxArgumentAsset);
            if (linkType == LinkType.Normal)
                UpdateReferenceColor(textBoxSourceCheckOrFlags);
            if (checkBoxHex.Checked)
            {
                UpdateReferenceColor(textBox1);
                UpdateReferenceColor(textBox2);
                UpdateReferenceColor(textBox3);
                UpdateReferenceColor(textBox4);
            }
            else
            {
                ResetReferenceDisplay(textBox1);
                ResetReferenceDisplay(textBox2);
                ResetReferenceDisplay(textBox3);
                ResetReferenceDisplay(textBox4);
            }
        }

        private void UpdateReferenceColor(TextBox textBox)
        {
            ResetReferenceDisplay(textBox);
            try
            {
                UpdateReferenceColor(textBox, GetAssetID(textBox.Text));
            }
            catch (Exception ex) when (ex is FormatException or OverflowException)
            {
                textBox.BackColor = Color.Red;
            }
        }

        private void UpdateReferenceColor(TextBox textBox, AssetID assetID)
        {
            ResetReferenceDisplay(textBox);
            bool missing = AssetReferenceDisplay.IsMissing(assetID);
            textBox.BackColor = missing ? AssetReferenceDisplay.MissingBackColor : bgColor;
            if (missing)
            {
                textBox.ForeColor = AssetReferenceDisplay.MissingForeColor;
                if (referenceDefaults.TryGetValue(textBox, out (Color ForeColor, string ToolTip) value))
                    toolTip1.SetToolTip(textBox, value.ToolTip + '\n' + AssetReferenceDisplay.MissingToolTip);
                else
                    toolTip1.SetToolTip(textBox, AssetReferenceDisplay.MissingToolTip);
            }
        }

        private void ResetReferenceDisplay(TextBox textBox)
        {
            textBox.BackColor = bgColor;
            textBox.ForeColor = referenceDefaults[textBox].ForeColor;
            toolTip1.SetToolTip(textBox, referenceDefaults[textBox].ToolTip);
        }

        private string GetAssetName(AssetID assetID) => HexUIntTypeConverter.StringFromAssetID(assetID);

        internal static AssetID ParseAssetID(string assetName)
        {
            if (HexUIntTypeConverter.Legacy)
                return Convert.ToUInt32(assetName, 16);
            return HexUIntTypeConverter.AssetIDFromString(assetName);
        }

        internal static int ParseLinkFlags(string text) => Convert.ToInt32(text);

        internal static float ParseLinkFloatParameter(string text) => float.Parse(text);

        private AssetID GetAssetID(string assetName) => ParseAssetID(assetName);

        internal static void NormalizePastedLink(Link link, LinkType linkType)
        {
            if (linkType == LinkType.Normal)
            {
                link.Time = 0;
                link.Flags = 0;
            }
            else
            {
                link.EventReceiveID = 0;
                if (linkType == LinkType.Progress)
                    link.Flags = 0;
                else if (linkType == LinkType.TimedRotu)
                    link.Enabled = true;
            }
        }

        private void buttonAdd_Click(object sender, EventArgs e)
        {
            bool prevShouldUpdate = ListBoxShouldUpdate;
            ListBoxShouldUpdate = false;
            listBoxLinks.BeginUpdate();
            try
            {
                listBoxLinks.Items.Add(new Link(game));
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
            var indices = new List<int>(listBoxLinks.SelectedIndices.Count);
            foreach (int i in listBoxLinks.SelectedIndices)
                indices.Add(i);
            indices.Sort();

            bool prevShouldUpdate = ListBoxShouldUpdate;
            ListBoxShouldUpdate = false;
            listBoxLinks.BeginUpdate();
            try
            {
                for (int i = indices.Count - 1; i >= 0; i--)
                    listBoxLinks.Items.RemoveAt(indices[i]);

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
            var selectedLinks = new List<Link>();
            foreach (var l in listBoxLinks.SelectedItems)
                selectedLinks.Add((Link)l);
            Clipboard.SetText(JsonConvert.SerializeObject(selectedLinks, Formatting.Indented));
        }

        private void buttonPaste_Click(object sender, EventArgs e)
        {
            try
            {
                var links = JsonConvert.DeserializeObject<List<Link>>(Clipboard.GetText());
                if (links == null)
                    throw new InvalidOperationException("Clipboard does not contain valid links.");

                foreach (var link in links)
                    NormalizePastedLink(link, linkType);

                bool prevShouldUpdate = ListBoxShouldUpdate;
                ListBoxShouldUpdate = false;
                listBoxLinks.BeginUpdate();
                try
                {
                    listBoxLinks.SelectedIndices.Clear();
                    if (links.Count > 0)
                    {
                        int startIndex = listBoxLinks.Items.Count;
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
                MessageBox.Show("Unable to paste links: " + ex.Message + ". Are you sure you have links copied?");
            }
        }

        private void listBoxEvents_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (ListBoxShouldUpdate)
            {
                if (listBoxLinks.SelectedItems.Count == 1)
                {
                    if (!groupBoxEventData.Enabled)
                        groupBoxEventData.Enabled = true;
                    ProgramIsChangingStuff = true;

                    Link assetEvent = (Link)listBoxLinks.Items[listBoxLinks.SelectedIndex];
                    comboRecieveEvent.SelectedIndex = assetEvent.EventReceiveID;
                    comboSendEvent.SelectedIndex = assetEvent.EventSendID;

                    textBoxTargetAsset.Text = GetAssetName(assetEvent.TargetAsset);
                    textBoxArgumentAsset.Text = GetAssetName(assetEvent.ArgumentAsset);

                    if (linkType == LinkType.Progress)
                        textBoxSourceCheckOrFlags.Text = assetEvent.Flags.ToString();
                    else if (linkType == LinkType.TimedRotu)
                        enabledcheckBox.Checked = assetEvent.Enabled;
                    else if (linkType == LinkType.Normal)
                        textBoxSourceCheckOrFlags.Text = GetAssetName(assetEvent.SourceCheckAsset);
                    else
                        textBoxSourceCheckOrFlags.Text = "";

                    numericUpDownTime.Value = (decimal)assetEvent.Time;

                    if (GetAssetName(assetEvent.Parameter1).StartsWith("0x") &&
                        GetAssetName(assetEvent.Parameter2).StartsWith("0x") &&
                        GetAssetName(assetEvent.Parameter3).StartsWith("0x") &&
                        GetAssetName(assetEvent.Parameter4).StartsWith("0x"))
                        checkBoxHex.Checked = false;
                    else
                        checkBoxHex.Checked = true;

                    checkBoxHex_CheckedChanged(null, null);

                    ProgramIsChangingStuff = false;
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

                if (previndex > 0)
                {
                    Link previous = (Link)listBoxLinks.Items[previndex - 1];
                    listBoxLinks.Items[previndex - 1] = (Link)listBoxLinks.Items[previndex];
                    listBoxLinks.Items[previndex] = previous;
                }

                listBoxLinks.SelectedIndices.Clear();
                listBoxLinks.SelectedIndex = Math.Max(previndex - 1, 0);
            }
        }

        private void buttonArrowDown_Click(object sender, EventArgs e)
        {
            if (listBoxLinks.SelectedItems.Count == 1)
            {
                int previndex = listBoxLinks.SelectedIndex;

                if (previndex < listBoxLinks.Items.Count - 1)
                {
                    Link post = (Link)listBoxLinks.Items[previndex + 1];
                    listBoxLinks.Items[previndex + 1] = (Link)listBoxLinks.Items[previndex];
                    listBoxLinks.Items[previndex] = post;
                }

                listBoxLinks.SelectedIndices.Clear();
                listBoxLinks.SelectedIndex = Math.Min(previndex + 1, listBoxLinks.Items.Count - 1);
            }
        }

        private void buttonCancel_Click(object sender, EventArgs e)
        {
            Close();
        }

        private void buttonOK_Click(object sender, EventArgs e)
        {
            Close();
        }

        private void comboReceiveEvent_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (!ProgramIsChangingStuff)
            {
                foreach (int i in listBoxLinks.SelectedIndices)
                    ((Link)listBoxLinks.Items[i]).EventReceiveID = (ushort)comboRecieveEvent.SelectedIndex;

                SetListBoxUpdate();
            }
        }

        private void comboSendEvent_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (!ProgramIsChangingStuff)
            {
                foreach (int i in listBoxLinks.SelectedIndices)
                    ((Link)listBoxLinks.Items[i]).EventSendID = (ushort)comboSendEvent.SelectedIndex;

                SetListBoxUpdate();
            }
        }

        private void textBoxTargetAsset_TextChanged(object sender, EventArgs e)
        {
            if (!ProgramIsChangingStuff)
            {
                ResetReferenceDisplay(textBoxTargetAsset);

                try
                {
                    AssetID targetAsset = GetAssetID(textBoxTargetAsset.Text);
                    foreach (int i in listBoxLinks.SelectedIndices)
                        ((Link)listBoxLinks.Items[i]).TargetAsset = targetAsset;
                    SetListBoxUpdate();
                    UpdateReferenceColor(textBoxTargetAsset, targetAsset);
                }
                catch
                {
                    textBoxTargetAsset.BackColor = Color.Red;
                }
            }
        }

        private void textBoxArgumentAsset_TextChanged(object sender, EventArgs e)
        {
            if (!ProgramIsChangingStuff)
            {
                ResetReferenceDisplay(textBoxArgumentAsset);

                try
                {
                    AssetID argumentAsset = GetAssetID(textBoxArgumentAsset.Text);
                    foreach (int i in listBoxLinks.SelectedIndices)
                        ((Link)listBoxLinks.Items[i]).ArgumentAsset = argumentAsset;
                    UpdateReferenceColor(textBoxArgumentAsset, argumentAsset);
                }
                catch
                {
                    textBoxArgumentAsset.BackColor = Color.Red;
                }
            }
        }

        private void textBoxSourceCheck_TextChanged(object sender, EventArgs e)
        {
            if (!ProgramIsChangingStuff)
            {
                ResetReferenceDisplay(textBoxSourceCheckOrFlags);

                try
                {
                    if (linkType == LinkType.Progress)
                    {
                        int flags = ParseLinkFlags(textBoxSourceCheckOrFlags.Text);
                        foreach (int i in listBoxLinks.SelectedIndices)
                            ((Link)listBoxLinks.Items[i]).Flags = flags;
                    }
                    else if (linkType == LinkType.Normal)
                    {
                        AssetID sourceCheckAsset = GetAssetID(textBoxSourceCheckOrFlags.Text);
                        foreach (int i in listBoxLinks.SelectedIndices)
                            ((Link)listBoxLinks.Items[i]).SourceCheckAsset = sourceCheckAsset;
                        UpdateReferenceColor(textBoxSourceCheckOrFlags, sourceCheckAsset);
                    }
                }
                catch
                {
                    textBoxSourceCheckOrFlags.BackColor = Color.Red;
                }
            }
        }

        private void numericUpDownTime_ValueChanged(object sender, EventArgs e)
        {
            if (!ProgramIsChangingStuff)
            {
                numericUpDownTime.BackColor = bgColor;

                try
                {
                    foreach (int i in listBoxLinks.SelectedIndices)
                        ((Link)listBoxLinks.Items[i]).Time = (float)numericUpDownTime.Value;
                    SetListBoxUpdate();
                }
                catch
                {
                    numericUpDownTime.BackColor = Color.Red;
                }
            }
        }

        private void SetListBoxUpdate()
        {
            bool prevShouldUpdate = ListBoxShouldUpdate;
            ListBoxShouldUpdate = false;
            listBoxLinks.BeginUpdate();
            try
            {
                var indices = new List<int>(listBoxLinks.SelectedIndices.Count);
                foreach (int i in listBoxLinks.SelectedIndices)
                    indices.Add(i);
                indices.Sort();

                listBoxLinks.SelectedIndices.Clear();

                foreach (int i in indices)
                    listBoxLinks.Items[i] = (Link)listBoxLinks.Items[i];

                foreach (int i in indices)
                    listBoxLinks.SetSelected(i, true);
            }
            finally
            {
                listBoxLinks.EndUpdate();
                ListBoxShouldUpdate = prevShouldUpdate;
            }
        }

        private void textBoxTargetAsset_Leave(object sender, EventArgs e)
        {
            if (listBoxLinks.SelectedItems.Count == 1)
            {
                ProgramIsChangingStuff = true;
                textBoxTargetAsset.Text = GetAssetName(((Link)listBoxLinks.Items[listBoxLinks.SelectedIndex]).TargetAsset);
                ProgramIsChangingStuff = false;
                UpdateReferenceColor(textBoxTargetAsset);
            }
        }

        private void textBoxArgumentAsset_Leave(object sender, EventArgs e)
        {
            if (listBoxLinks.SelectedItems.Count == 1)
            {
                ProgramIsChangingStuff = true;
                textBoxArgumentAsset.Text = GetAssetName(((Link)listBoxLinks.Items[listBoxLinks.SelectedIndex]).ArgumentAsset);
                ProgramIsChangingStuff = false;
                UpdateReferenceColor(textBoxArgumentAsset);
            }
        }

        private void textBoxSourceCheck_Leave(object sender, EventArgs e)
        {
            if (listBoxLinks.SelectedItems.Count == 1 && linkType == LinkType.Normal)
            {
                ProgramIsChangingStuff = true;
                textBoxSourceCheckOrFlags.Text = GetAssetName(((Link)listBoxLinks.Items[listBoxLinks.SelectedIndex]).SourceCheckAsset);
                ProgramIsChangingStuff = false;
                UpdateReferenceColor(textBoxSourceCheckOrFlags);
            }
        }

        private void checkBoxHex_CheckedChanged(object sender, EventArgs e)
        {
            if (listBoxLinks.SelectedIndex < 0 || listBoxLinks.SelectedItem is not Link assetEvent)
                return;

            using (BeginUiMutation())
            {
                if (checkBoxHex.Checked)
                {
                    textBox1.Text = GetAssetName(assetEvent.Parameter1);
                    textBox2.Text = GetAssetName(assetEvent.Parameter2);
                    textBox3.Text = GetAssetName(assetEvent.Parameter3);
                    textBox4.Text = GetAssetName(assetEvent.Parameter4);
                }
                else
                {
                    textBox1.Text = assetEvent.FloatParameter1.ToString("0.0000");
                    textBox2.Text = assetEvent.FloatParameter2.ToString("0.0000");
                    textBox3.Text = assetEvent.FloatParameter3.ToString("0.0000");
                    textBox4.Text = assetEvent.FloatParameter4.ToString("0.0000");
                }
            }

            UpdateReferenceColors();
        }

        private void textBox1_TextChanged(object sender, EventArgs e)
        {
            ResetReferenceDisplay(textBox1);

            if (!ProgramIsChangingStuff)
            {
                try
                {
                    if (checkBoxHex.Checked)
                    {
                        AssetID value = GetAssetID(textBox1.Text);
                        foreach (int i in listBoxLinks.SelectedIndices)
                            ((Link)listBoxLinks.Items[i]).Parameter1 = value;
                        SetListBoxUpdate();
                        UpdateReferenceColor(textBox1, value);
                    }
                    else
                    {
                        float value = ParseLinkFloatParameter(textBox1.Text);
                        foreach (int i in listBoxLinks.SelectedIndices)
                            ((Link)listBoxLinks.Items[i]).FloatParameter1 = value;
                        SetListBoxUpdate();
                    }
                }
                catch
                {
                    textBox1.BackColor = Color.Red;
                }
            }
        }

        private void textBox2_TextChanged(object sender, EventArgs e)
        {
            ResetReferenceDisplay(textBox2);

            if (!ProgramIsChangingStuff)
            {
                try
                {
                    if (checkBoxHex.Checked)
                    {
                        AssetID value = GetAssetID(textBox2.Text);
                        foreach (int i in listBoxLinks.SelectedIndices)
                            ((Link)listBoxLinks.Items[i]).Parameter2 = value;
                        SetListBoxUpdate();
                        UpdateReferenceColor(textBox2, value);
                    }
                    else
                    {
                        float value = ParseLinkFloatParameter(textBox2.Text);
                        foreach (int i in listBoxLinks.SelectedIndices)
                            ((Link)listBoxLinks.Items[i]).FloatParameter2 = value;
                        SetListBoxUpdate();
                    }
                }
                catch
                {
                    textBox2.BackColor = Color.Red;
                }
            }
        }

        private void textBox3_TextChanged(object sender, EventArgs e)
        {
            ResetReferenceDisplay(textBox3);

            if (!ProgramIsChangingStuff)
            {
                try
                {
                    if (checkBoxHex.Checked)
                    {
                        AssetID value = GetAssetID(textBox3.Text);
                        foreach (int i in listBoxLinks.SelectedIndices)
                            ((Link)listBoxLinks.Items[i]).Parameter3 = value;
                        SetListBoxUpdate();
                        UpdateReferenceColor(textBox3, value);
                    }
                    else
                    {
                        float value = ParseLinkFloatParameter(textBox3.Text);
                        foreach (int i in listBoxLinks.SelectedIndices)
                            ((Link)listBoxLinks.Items[i]).FloatParameter3 = value;
                        SetListBoxUpdate();
                    }
                }
                catch
                {
                    textBox3.BackColor = Color.Red;
                }
            }
        }

        private void textBox4_TextChanged(object sender, EventArgs e)
        {
            ResetReferenceDisplay(textBox4);

            if (!ProgramIsChangingStuff)
            {
                try
                {
                    if (checkBoxHex.Checked)
                    {
                        AssetID value = GetAssetID(textBox4.Text);
                        foreach (int i in listBoxLinks.SelectedIndices)
                            ((Link)listBoxLinks.Items[i]).Parameter4 = value;
                        SetListBoxUpdate();
                        UpdateReferenceColor(textBox4, value);
                    }
                    else
                    {
                        float value = ParseLinkFloatParameter(textBox4.Text);
                        foreach (int i in listBoxLinks.SelectedIndices)
                            ((Link)listBoxLinks.Items[i]).FloatParameter4 = value;
                        SetListBoxUpdate();
                    }
                }
                catch
                {
                    textBox4.BackColor = Color.Red;
                }
            }
        }

        private void textBox_Leave(object sender, EventArgs e)
        {
            checkBoxHex_CheckedChanged(null, null);
        }

        private void button1_Click(object sender, EventArgs e)
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo() { FileName = AboutBox.WikiLink + "Events", UseShellExecute = true});
        }

        private void buttonTargetSelf_Click(object sender, EventArgs e)
        {
            textBoxTargetAsset.Text = GetAssetName(thisAssetID);
        }

        private void buttonTargetPlus1_Click(object sender, EventArgs e)
        {
            string assetName = textBoxTargetAsset.Text;
            var match = System.Text.RegularExpressions.Regex.Match(assetName, @"\d+$");

            if (match.Success && int.TryParse(match.Value, out int num))
            {
                textBoxTargetAsset.Text = string.Concat(assetName.AsSpan(0, match.Index), (num + 1).ToString($"D{match.Length}"));
            }
            else
            {
                MessageBox.Show("Unable to find sequence number in asset name");
            }
        }

        private void enabledcheckBox_CheckedChanged(object sender, EventArgs e)
        {
            ProgramIsChangingStuff = true;

            foreach (int i in listBoxLinks.SelectedIndices)
            {
                if (enabledcheckBox.Checked)
                    ((Link)listBoxLinks.Items[i]).Enabled = true;
                else
                    ((Link)listBoxLinks.Items[i]).Enabled = false;
            }

            SetListBoxUpdate();
            ProgramIsChangingStuff = false;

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