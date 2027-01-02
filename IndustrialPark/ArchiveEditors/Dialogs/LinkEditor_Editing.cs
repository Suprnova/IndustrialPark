using IndustrialPark.Assets;
using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors.Dialogs
{
    public partial class LinkEditor
    {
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
                ResetParameterReferenceDisplay(textBox1, LinkEditorField.Parameter1);
                ResetParameterReferenceDisplay(textBox2, LinkEditorField.Parameter2);
                ResetParameterReferenceDisplay(textBox3, LinkEditorField.Parameter3);
                ResetParameterReferenceDisplay(textBox4, LinkEditorField.Parameter4);
            }
        }

        private void ResetParameterReferenceDisplay(TextBox textBox, LinkEditorField field)
        {
            ResetReferenceDisplay(textBox);
            if (state.IsFieldInvalid(field))
                textBox.BackColor = Color.Red;
        }

        private void UpdateReferenceColor(TextBox textBox)
        {
            ResetReferenceDisplay(textBox);
            try
            {
                UpdateReferenceColor(textBox, GetAssetID(textBox.Text));
            }
            catch (Exception ex) when (ex is FormatException or OverflowException or ArgumentOutOfRangeException)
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

        private void comboReceiveEvent_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (!ProgramIsChangingStuff && comboRecieveEvent.SelectedIndex >= 0)
            {
                foreach (int i in listBoxLinks.SelectedIndices)
                    ((Link)listBoxLinks.Items[i]).EventReceiveID = (ushort)comboRecieveEvent.SelectedIndex;

                SetListBoxUpdate();
            }
        }

        private void comboSendEvent_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (!ProgramIsChangingStuff && comboSendEvent.SelectedIndex >= 0)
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
                    state.SetFieldValidity(LinkEditorField.TargetAsset, true);
                    SetListBoxUpdate();
                    UpdateReferenceColor(textBoxTargetAsset, targetAsset);
                }
                catch
                {
                    state.SetFieldValidity(LinkEditorField.TargetAsset, false);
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
                    state.SetFieldValidity(LinkEditorField.ArgumentAsset, true);
                    UpdateReferenceColor(textBoxArgumentAsset, argumentAsset);
                }
                catch
                {
                    state.SetFieldValidity(LinkEditorField.ArgumentAsset, false);
                    textBoxArgumentAsset.BackColor = Color.Red;
                }
            }
        }

        private void textBoxSourceCheck_TextChanged(object sender, EventArgs e)
        {
            if (!ProgramIsChangingStuff)
            {
                ResetReferenceDisplay(textBoxSourceCheckOrFlags);

                LinkSourceCheckOrFlagsEditResult result = state.ApplySourceCheckOrFlagsText(
                    textBoxSourceCheckOrFlags.Text,
                    linkType,
                    listBoxLinks.SelectedIndices.Cast<int>());

                if (!result.Succeeded)
                    textBoxSourceCheckOrFlags.BackColor = Color.Red;
                else if (result.UpdatedSourceCheckReference)
                    UpdateReferenceColor(textBoxSourceCheckOrFlags, result.ParsedAssetId);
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
                    state.SetFieldValidity(LinkEditorField.Time, true);
                    SetListBoxUpdate();
                }
                catch
                {
                    state.SetFieldValidity(LinkEditorField.Time, false);
                    numericUpDownTime.BackColor = Color.Red;
                }
            }
        }

        private void textBoxTargetAsset_Leave(object sender, EventArgs e)
        {
            if (state.IsFieldInvalid(LinkEditorField.TargetAsset))
                return;

            if (listBoxLinks.SelectedItems.Count == 1)
            {
                using (BeginUiMutation())
                    textBoxTargetAsset.Text = GetAssetName(((Link)listBoxLinks.Items[listBoxLinks.SelectedIndex]).TargetAsset);
                UpdateReferenceColor(textBoxTargetAsset);
            }
        }

        private void textBoxArgumentAsset_Leave(object sender, EventArgs e)
        {
            if (state.IsFieldInvalid(LinkEditorField.ArgumentAsset))
                return;

            if (listBoxLinks.SelectedItems.Count == 1)
            {
                using (BeginUiMutation())
                    textBoxArgumentAsset.Text = GetAssetName(((Link)listBoxLinks.Items[listBoxLinks.SelectedIndex]).ArgumentAsset);
                UpdateReferenceColor(textBoxArgumentAsset);
            }
        }

        private void textBoxSourceCheck_Leave(object sender, EventArgs e)
        {
            if (state.IsFieldInvalid(LinkEditorField.SourceCheckOrFlags))
                return;

            if (listBoxLinks.SelectedItems.Count == 1 && linkType == LinkType.Normal)
            {
                using (BeginUiMutation())
                    textBoxSourceCheckOrFlags.Text = GetAssetName(((Link)listBoxLinks.Items[listBoxLinks.SelectedIndex]).SourceCheckAsset);
                UpdateReferenceColor(textBoxSourceCheckOrFlags);
            }
        }

        private void checkBoxHex_CheckedChanged(object sender, EventArgs e)
        {
            if (listBoxLinks.SelectedIndex < 0 || listBoxLinks.SelectedItem is not Link assetEvent)
                return;

            state.ClearParameterErrors();

            using (BeginUiMutation())
            {
                var (p1, p2, p3, p4) = LinkEditorCoordinator.FormatParameters(assetEvent, checkBoxHex.Checked, GetAssetName);
                textBox1.Text = p1;
                textBox2.Text = p2;
                textBox3.Text = p3;
                textBox4.Text = p4;
            }

            UpdateReferenceColors();
        }

        private void HandleParameterTextChanged(int parameterIndex, TextBox textBox)
        {
            ResetReferenceDisplay(textBox);

            if (ProgramIsChangingStuff)
                return;

            LinkParameterEditResult result = state.ApplyParameterText(
                parameterIndex,
                textBox.Text,
                checkBoxHex.Checked,
                listBoxLinks.SelectedIndices.Cast<int>());

            if (!result.Succeeded)
            {
                textBox.BackColor = Color.Red;
                return;
            }

            SetListBoxUpdate();
            if (result.IsHexMode)
                UpdateReferenceColor(textBox, result.ParsedAssetId);
        }

        private void textBox1_TextChanged(object sender, EventArgs e) => HandleParameterTextChanged(0, textBox1);

        private void textBox2_TextChanged(object sender, EventArgs e) => HandleParameterTextChanged(1, textBox2);

        private void textBox3_TextChanged(object sender, EventArgs e) => HandleParameterTextChanged(2, textBox3);

        private void textBox4_TextChanged(object sender, EventArgs e) => HandleParameterTextChanged(3, textBox4);

        private bool TryGetParameterIndex(TextBox textBox, out int parameterIndex)
        {
            if (ReferenceEquals(textBox, textBox1))
            {
                parameterIndex = 0;
                return true;
            }
            if (ReferenceEquals(textBox, textBox2))
            {
                parameterIndex = 1;
                return true;
            }
            if (ReferenceEquals(textBox, textBox3))
            {
                parameterIndex = 2;
                return true;
            }
            if (ReferenceEquals(textBox, textBox4))
            {
                parameterIndex = 3;
                return true;
            }

            parameterIndex = -1;
            return false;
        }

        private void textBox_Leave(object sender, EventArgs e)
        {
            if (sender is not TextBox textBox || !TryGetParameterIndex(textBox, out int parameterIndex))
                return;

            if (state.IsFieldInvalid(LinkEditorState.GetParameterField(parameterIndex)))
                return;

            if (listBoxLinks.SelectedItems.Count != 1 || listBoxLinks.SelectedItem is not Link assetEvent)
                return;

            using (BeginUiMutation())
                textBox.Text = LinkEditorState.FormatParameterText(assetEvent, parameterIndex, checkBoxHex.Checked, GetAssetName);

            if (checkBoxHex.Checked)
                UpdateReferenceColor(textBox);
            else
                ResetReferenceDisplay(textBox);
        }

        private void enabledcheckBox_CheckedChanged(object sender, EventArgs e)
        {
            if (ProgramIsChangingStuff)
                return;

            using (BeginUiMutation())
            {
                state.ApplyEnabledState(enabledcheckBox.Checked, listBoxLinks.SelectedIndices.Cast<int>());
                SetListBoxUpdate();
            }
        }
    }
}
