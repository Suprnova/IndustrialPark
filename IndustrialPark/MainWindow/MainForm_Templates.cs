using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using IndustrialPark.MainWindow.Other;
using IndustrialPark.MainWindow.Forms;

namespace IndustrialPark.MainWindow;

public partial class MainForm
{
    private TemplateRefreshCoordinator userTemplateRefreshCoordinator;
    private bool isUpdatingUserTemplateComboBox;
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

    internal static void ApplyUserTemplateNames(
        IReadOnlyList<string> names,
        Action clearItems,
        Action<string> addItem,
        Func<int> getWidth,
        Action<int> setWidth)
    {
        clearItems();

        if (names == null || names.Count == 0)
            return;

        int initialWidth = getWidth();
        int maxWidth = initialWidth;

        for (int i = 0; i < names.Count; i++)
        {
            string fileName = names[i];
            addItem(fileName);

            int candidateWidth = 8 * fileName.Length;
            if (candidateWidth > maxWidth)
                maxWidth = candidateWidth;
        }

        if (maxWidth > initialWidth)
            setWidth(maxWidth);
    }

    public void ApplyUserTemplateNames(IReadOnlyList<string> names)
    {
        userTemplateRefreshCoordinator?.NextGeneration();
        ApplyUserTemplateNamesInternal(names);
    }

    private bool IsUserTemplateComboBoxDisposed() =>
        IsDisposed || Disposing || toolStripComboBoxUserTemplate == null || toolStripComboBoxUserTemplate.IsDisposed;

    internal static async Task<bool> RunGuardedTemplateRefreshAsync(
        Func<Task> refreshAsync,
        Func<bool> isDisposed,
        Action<Exception> onError = null)
    {
        ArgumentNullException.ThrowIfNull(refreshAsync);

        if (isDisposed?.Invoke() == true)
            return false;

        try
        {
            await refreshAsync();
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
        catch (Exception ex)
        {
            if (isDisposed?.Invoke() != true)
                onError?.Invoke(ex);

            return false;
        }
    }

    private void ApplyUserTemplateNamesInternal(IReadOnlyList<string> names)
    {
        if (IsUserTemplateComboBoxDisposed())
            return;

        isUpdatingUserTemplateComboBox = true;
        toolStripComboBoxUserTemplate.BeginUpdate();
        try
        {
            ApplyUserTemplateNames(
                names,
                clearItems: () => toolStripComboBoxUserTemplate.Items.Clear(),
                addItem: fileName => toolStripComboBoxUserTemplate.Items.Add(fileName),
                getWidth: () => toolStripComboBoxUserTemplate.Size.Width,
                setWidth: width => toolStripComboBoxUserTemplate.Size = new Size(width, toolStripComboBoxUserTemplate.Size.Height));

            var reconciled = MainFormWorkspaceCoordinator.ReconcileUserTemplateSelection(
                names,
                CurrentAssetTemplate,
                CurrentUserTemplate,
                toolStripStatusLabelTemplate.Text);

            toolStripComboBoxUserTemplate.SelectedIndex = reconciled.SelectedIndex;
            CurrentAssetTemplate = reconciled.CurrentAssetTemplate;
            CurrentUserTemplate = reconciled.CurrentUserTemplate;
            toolStripStatusLabelTemplate.Text = reconciled.StatusLabelText;
        }
        finally
        {
            toolStripComboBoxUserTemplate.EndUpdate();
            isUpdatingUserTemplateComboBox = false;
        }
    }

    public void UpdateUserTemplateComboBox()
    {
        if (IsUserTemplateComboBoxDisposed())
            return;

        _ = UpdateUserTemplateComboBoxSafelyAsync();
    }

    internal Task<bool> UpdateUserTemplateComboBoxSafelyAsync() =>
        RunGuardedTemplateRefreshAsync(
            UpdateUserTemplateComboBoxAsync,
            IsUserTemplateComboBoxDisposed);

    internal Task UpdateUserTemplateComboBoxAsync()
    {
        if (IsUserTemplateComboBoxDisposed())
            return Task.CompletedTask;

        var coordinator = userTemplateRefreshCoordinator ??= new TemplateRefreshCoordinator();
        string folder = UserTemplateManager.UserTemplatesFolder;

        return coordinator.RefreshAsync(
            listTemplatesAsync: () => Task.Run(() => UserTemplateStore.EnsureAndListTemplateNames(folder)),
            isDisposed: IsUserTemplateComboBoxDisposed,
            applyResult: listResult =>
            {
                string[] names = listResult.Success ? listResult.Value : [];
                ApplyUserTemplateNamesInternal(names);

                var templateManager = Program.UserTemplateManager;
                if (templateManager != null && !templateManager.IsDisposed && !templateManager.Disposing)
                    templateManager.ApplyTemplateNames(names);
            });
    }

    private void SetTemplateCase(TemplateNameCase templateCase)
    {
        AssetFactory.TemplateCase = templateCase;
        foreach (ToolStripMenuItem item in templateCaseToolStripMenuItem.DropDownItems)
            item.Checked = (TemplateNameCase)item.Tag == templateCase;
    }

    private async void userTemplateToolStripMenuItem_Click(object sender, EventArgs e) =>
        await UpdateUserTemplateComboBoxSafelyAsync();

    private void toolStripComboBoxUserTemplate_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (isUpdatingUserTemplateComboBox)
            return;

        if (toolStripComboBoxUserTemplate.SelectedIndex != -1)
        {
            UnselectTemplateButtons();
            CurrentAssetTemplate = AssetTemplate.User_Template;
            CurrentUserTemplate = toolStripComboBoxUserTemplate.SelectedItem.ToString();
            toolStripStatusLabelTemplate.Text = MainFormWorkspaceCoordinator.FormatUserTemplateStatusText(CurrentUserTemplate);
        }
    }
}
