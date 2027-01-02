using IndustrialPark.Archives;
using IndustrialPark.Other.Async;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using IndustrialPark.Other;
using IndustrialPark.MainWindow.Other;

namespace IndustrialPark.MainWindow.Forms;

public partial class UserTemplateManager : OwnerFocusForm
{
    public static string UserTemplatesFolder => Path.Combine(MainForm.PathToUserFolder, "UserTemplates");

    private readonly TemplateRefreshCoordinator refreshCoordinator = new();
    private readonly ExclusiveAsyncActionGate actionGate;

    public UserTemplateManager()
    {
        InitializeComponent();
        actionGate = new ExclusiveAsyncActionGate(
            isShutdownRequested: () => IsDisposed || Disposing,
            isClosingOrSaving: () => false,
            getShutdownToken: () => CancellationToken.None);
    }

    protected override bool HideOnUserClose => true;

    internal static TemplateIoResult TryEnsureTemplatesDirectory(string folderPath) => UserTemplateStore.TryEnsureTemplatesDirectory(folderPath);
    internal static TemplateIoResult<string[]> TryListTemplateNames(string folderPath) => UserTemplateStore.TryListTemplateNames(folderPath);
    internal static TemplateIoResult<string[]> EnsureAndListTemplateNames(string folderPath) => UserTemplateStore.EnsureAndListTemplateNames(folderPath);
    internal static TemplateIoResult<string> TryReadTemplateText(string folderPath, string templateName) => UserTemplateStore.TryReadTemplateText(folderPath, templateName);
    internal static TemplateIoResult TryWriteTemplateText(string folderPath, string templateName, string content) => UserTemplateStore.TryWriteTemplateText(folderPath, templateName, content);
    internal static TemplateIoResult TryDeleteTemplate(string folderPath, string templateName) => UserTemplateStore.TryDeleteTemplate(folderPath, templateName);
    internal static TemplateIoResult TryRenameTemplate(string folderPath, string currentName, string newName) => UserTemplateStore.TryRenameTemplate(folderPath, currentName, newName);
    internal static bool TryCopyTemplateText(string text, Action<string> setClipboardText, out string errorMessage) => UserTemplateStore.TryCopyTemplateText(text, setClipboardText, out errorMessage);
    internal static string SanitizeTemplateFileName(string name) => UserTemplateClipboardParser.SanitizeTemplateFileName(name);
    internal static string BuildTemplateFileName(IEnumerable<AssetClipboard> clipboard) => UserTemplateClipboardParser.BuildTemplateFileName(clipboard);
    internal static bool TryExtractTemplateFileNameFromJson(string json, out string templateName, out string errorMessage) => UserTemplateClipboardParser.TryExtractTemplateFileNameFromJson(json, out templateName, out errorMessage);

    internal bool CanShowUserAlert() => CanShowUserAlert(IsDisposed, Disposing, Visible);
    internal static bool CanShowUserAlert(bool isDisposed, bool disposing, bool visible) => !isDisposed && !disposing && visible;

    internal static bool TryShowUserAlert(
        IWin32Window owner, bool isDisposed, bool disposing, bool visible,
        string text, string caption = null, MessageBoxButtons? buttons = null, MessageBoxIcon? icon = null)
    {
        if (!CanShowUserAlert(isDisposed, disposing, visible))
            return false;

        if (caption != null && buttons.HasValue && icon.HasValue)
            MessageBox.Show(owner, text, caption, buttons.Value, icon.Value);
        else
            MessageBox.Show(owner, text);
        return true;
    }

    private void ShowUserAlert(string text) => TryShowUserAlert(this, IsDisposed, Disposing, Visible, text);
    private void ShowErrorAlert(string text, MessageBoxIcon icon = MessageBoxIcon.Error) =>
        TryShowUserAlert(this, IsDisposed, Disposing, Visible, text, "Error", MessageBoxButtons.OK, icon);

    private bool IsListBoxDisposed() =>
        IsDisposed || Disposing || listBoxTemplates == null || listBoxTemplates.IsDisposed;

    private void SetActionButtonsEnabled(bool enabled)
    {
        if (IsDisposed || Disposing) return;
        foreach (Button button in new[] { buttonCopy, buttonPaste, buttonDelete, buttonRename })
            if (button != null && !button.IsDisposed) button.Enabled = enabled;
    }

    private Task<WorkspaceActionStatus> RunGuardedActionAsync(Func<Task> action, string errorPrefix) =>
        actionGate.RunGuardedAsync(
            async _ =>
            {
                SetActionButtonsEnabled(false);
                try { await action(); }
                finally { SetActionButtonsEnabled(true); }
            },
            isUiDisposed: () => IsDisposed || Disposing,
            onError: ex => ShowErrorAlert($"{errorPrefix}: {ex.Message}"));

    private bool TryGetSelectedTemplateName(out string templateName)
    {
        templateName = !IsListBoxDisposed() && listBoxTemplates.SelectedItem is string selected ? selected : null;
        return templateName != null;
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (CanShowUserAlert() && !actionGate.IsRunning) _ = RefreshListBoxSafelyAsync(showErrors: false);
    }

    internal async Task RefreshListBoxSafelyAsync(bool showErrors = false)
    {
        try { await UpdateListBoxAsync(showErrors); }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
        catch (Exception ex) { if (showErrors) ShowErrorAlert($"Unable to refresh user templates: {ex.Message}"); }
    }

    internal void ApplyTemplateNames(IReadOnlyList<string> names)
    {
        if (IsListBoxDisposed()) return;
        refreshCoordinator.NextGeneration();
        PopulateListBox(names);
    }

    private void PopulateListBox(IReadOnlyList<string> names)
    {
        if (IsListBoxDisposed()) return;
        listBoxTemplates.BeginUpdate();
        try
        {
            listBoxTemplates.Items.Clear();
            if (names != null)
                for (int i = 0; i < names.Count; i++)
                    listBoxTemplates.Items.Add(names[i]);
        }
        finally { listBoxTemplates.EndUpdate(); }
    }

    internal Task UpdateListBoxAsync(bool showErrors = true)
    {
        if (IsDisposed || Disposing) return Task.CompletedTask;
        string folder = UserTemplatesFolder;
        return refreshCoordinator.RefreshAsync(
            listTemplatesAsync: () => Task.Run(() => UserTemplateStore.EnsureAndListTemplateNames(folder)),
            isDisposed: () => IsDisposed || Disposing,
            applyResult: listResult =>
            {
                string[] names = listResult.Success ? listResult.Value : [];
                PopulateListBox(names);
                if (!listResult.Success && showErrors) ShowErrorAlert(listResult.ErrorMessage);
                if (Program.MainForm is { IsDisposed: false, Disposing: false } mainForm)
                    mainForm.ApplyUserTemplateNames(names);
            });
    }

    private async Task RunTemplateIoAndRefreshAsync(Func<string, TemplateIoResult> ioAction)
    {
        string folder = UserTemplatesFolder;
        var result = await Task.Run(() => ioAction(folder));
        if (IsDisposed || Disposing) return;
        if (!result.Success) { ShowErrorAlert(result.ErrorMessage); return; }
        await UpdateListBoxAsync();
    }

    private void listBox1_KeyDown(object sender, KeyEventArgs e)
    {
        if (listBoxTemplates.SelectedItem != null && e.KeyCode == Keys.Delete)
            buttonDelete_Click(sender, e);
    }

    private void listBoxTemplates_MouseDoubleClick(object sender, MouseEventArgs e) =>
        buttonRename_Click(null, null);

    private async void buttonCopy_Click(object sender, EventArgs e)
    {
        if (!TryGetSelectedTemplateName(out string templateName))
            return;

        await RunGuardedActionAsync(async () =>
        {
            string folder = UserTemplatesFolder;
            var readResult = await Task.Run(() => UserTemplateStore.TryReadTemplateText(folder, templateName));
            if (IsDisposed || Disposing)
                return;

            if (!readResult.Success) { ShowErrorAlert(readResult.ErrorMessage); return; }
            if (!string.IsNullOrEmpty(readResult.Value) &&
                !UserTemplateStore.TryCopyTemplateText(readResult.Value, Clipboard.SetText, out string copyError))
            {
                ShowErrorAlert(string.IsNullOrEmpty(copyError)
                    ? "Unable to copy template to clipboard."
                    : $"Unable to copy template to clipboard: {copyError}");
            }
        }, "Unable to copy template");
    }

    private async void buttonPaste_Click(object sender, EventArgs e) =>
        await RunGuardedActionAsync(async () =>
        {
            string clipboardText;
            try { clipboardText = Clipboard.GetText(); }
            catch (Exception ex) { ShowUserAlert($"Error pasting objects from clipboard: {ex.Message}. Are you sure you have assets copied?"); return; }

            string folder = UserTemplatesFolder;
            var pasteResult = await Task.Run(() => UserTemplateStore.TrySaveClipboardTemplate(folder, clipboardText));
            if (IsDisposed || Disposing)
                return;

            if (!pasteResult.Success)
            {
                if (pasteResult.IsValidationError) ShowUserAlert(pasteResult.ErrorMessage);
                else ShowErrorAlert(pasteResult.ErrorMessage);
                return;
            }

            await UpdateListBoxAsync();
        }, "Unable to paste template");

    private async void buttonDelete_Click(object sender, EventArgs e)
    {
        if (!TryGetSelectedTemplateName(out string templateName))
            return;

        await RunGuardedActionAsync(
            () => RunTemplateIoAndRefreshAsync(folder => UserTemplateStore.TryDeleteTemplate(folder, templateName)),
            "Unable to delete template");
    }

    private async void buttonRename_Click(object sender, EventArgs e)
    {
        if (!TryGetSelectedTemplateName(out string currentName))
            return;

        await RunGuardedActionAsync(async () =>
        {
            string newName = EditName.GetName(currentName, "Template Name", out bool okED, this);
            if (!okED || IsDisposed || Disposing)
                return;

            string sanitizedName = UserTemplateClipboardParser.SanitizeTemplateFileName(newName);
            if (string.IsNullOrEmpty(sanitizedName)) { ShowErrorAlert("Invalid template name.", MessageBoxIcon.Warning); return; }
            if (string.Equals(currentName, sanitizedName, StringComparison.Ordinal))
                return;

            await RunTemplateIoAndRefreshAsync(folder => UserTemplateStore.TryRenameTemplate(folder, currentName, sanitizedName));
        }, "Unable to rename template");
    }
}
