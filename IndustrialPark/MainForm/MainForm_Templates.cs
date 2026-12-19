using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Drawing;
using System.Windows.Forms;

namespace IndustrialPark;

public partial class MainForm
{
    private void UnselectTemplateButtons()
    {
        foreach (var i in templateButtons)
            i.Checked = false;
    }

    private void SelectPreviousTemplate()
    {
        if (CurrentAssetTemplate == AssetTemplate.User_Template)
        {
            int nextIndex = MainFormWorkspaceCoordinator.GetPreviousTemplateIndex(
                toolStripComboBoxUserTemplate.SelectedIndex,
                toolStripComboBoxUserTemplate.Items.Count);
            if (nextIndex >= 0)
                toolStripComboBoxUserTemplate.SelectedIndex = nextIndex;
        }
        else if (templateButtons != null && templateButtons.Count > 0)
        {
            int checkedIndex = templateButtons.FindIndex(b => b.Checked);
            int targetIndex = MainFormWorkspaceCoordinator.GetPreviousTemplateIndex(checkedIndex, templateButtons.Count);
            if (targetIndex >= 0)
                templateButtons[targetIndex].PerformClick();
        }
    }

    private void SelectNextTemplate()
    {
        if (CurrentAssetTemplate == AssetTemplate.User_Template)
        {
            int nextIndex = MainFormWorkspaceCoordinator.GetNextTemplateIndex(
                toolStripComboBoxUserTemplate.SelectedIndex,
                toolStripComboBoxUserTemplate.Items.Count);
            if (nextIndex >= 0)
                toolStripComboBoxUserTemplate.SelectedIndex = nextIndex;
        }
        else if (templateButtons != null && templateButtons.Count > 0)
        {
            int checkedIndex = templateButtons.FindIndex(b => b.Checked);
            int targetIndex = MainFormWorkspaceCoordinator.GetNextTemplateIndex(checkedIndex, templateButtons.Count);
            if (targetIndex >= 0)
                templateButtons[targetIndex].PerformClick();
        }
    }

    private void TemplateToolStripItemClick(object sender, EventArgs e)
    {
        var item = (ToolStripMenuItem)sender;
        var template = (AssetTemplate)item.Tag;

        UnselectTemplateButtons();

        CurrentAssetTemplate = template;
        toolStripStatusLabelTemplate.Text = "Template: " + item.Text;
        toolStripComboBoxUserTemplate.SelectedItem = null;
        item.Checked = true;
    }

    public void UpdateUserTemplateComboBox()
    {
        if (IsDisposed || Disposing || toolStripComboBoxUserTemplate == null || toolStripComboBoxUserTemplate.IsDisposed)
            return;

        toolStripComboBoxUserTemplate.BeginUpdate();
        try
        {
            toolStripComboBoxUserTemplate.Items.Clear();

            var listResult = UserTemplateManager.TryListTemplateNames(UserTemplateManager.UserTemplatesFolder);
            if (!listResult.Success)
                return;

            foreach (string fileName in listResult.Value)
            {
                toolStripComboBoxUserTemplate.Items.Add(fileName);

                if (toolStripComboBoxUserTemplate.Size.Width < 8 * fileName.Length)
                    toolStripComboBoxUserTemplate.Size = new Size(8 * fileName.Length, toolStripComboBoxUserTemplate.Size.Height);
            }
        }
        finally
        {
            toolStripComboBoxUserTemplate.EndUpdate();
        }
    }

    private void SetTemplateCase(TemplateNameCase templateCase)
    {
        AssetFactory.TemplateCase = templateCase;
        foreach (ToolStripMenuItem item in templateCaseToolStripMenuItem.DropDownItems)
            item.Checked = (TemplateNameCase)item.Tag == templateCase;
    }

    private void userTemplateToolStripMenuItem_Click(object sender, EventArgs e) => UpdateUserTemplateComboBox();

    private void toolStripComboBoxUserTemplate_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (toolStripComboBoxUserTemplate.SelectedIndex != -1)
        {
            UnselectTemplateButtons();
            CurrentAssetTemplate = AssetTemplate.User_Template;
            CurrentUserTemplate = toolStripComboBoxUserTemplate.SelectedItem.ToString();
            toolStripStatusLabelTemplate.Text = $"Template: {toolStripComboBoxUserTemplate.SelectedItem} (User)";
        }
    }
}
