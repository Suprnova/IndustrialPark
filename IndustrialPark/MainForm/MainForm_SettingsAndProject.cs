using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace IndustrialPark;

public partial class MainForm
{
    private void updateReferencesToolStripMenuItem_Click(object sender, EventArgs e)
    {
        updateReferencesToolStripMenuItem.Checked = !updateReferencesToolStripMenuItem.Checked;
        ArchiveEditor.UpdateReferencesOnCopy = updateReferencesToolStripMenuItem.Checked;
    }

    private void createBackupWhenSavingToolStripMenuItem_Click(object sender, EventArgs e)
    {
        bool? value = sender == alwaysCreateBackupToolStripMenuItem ? true :
            sender == neverCreateBackupToolStripMenuItem ? false : null;
        SetCreateBackupWhenSaving(value);
    }

    private void replaceAssetsOnPasteToolStripMenuItem_Click(object sender, EventArgs e)
    {
        bool? value = sender == alwaysReplaceAssetsOnPasteToolStripMenuItem ? true :
            sender == neverReplaceAssetsOnPasteToolStripMenuItem ? false : null;
        SetReplaceAssetsOnPaste(value);
    }

    private void useLegacyAssetTypeFormatToolStripMenuItem_Click(object sender, EventArgs e)
    {
        useLegacyAssetTypeFormatToolStripMenuItem.Checked = !useLegacyAssetTypeFormatToolStripMenuItem.Checked;
        AssetTypeContainer.LegacyAssetNameFormat = useLegacyAssetTypeFormatToolStripMenuItem.Checked;
        SetupAssetVisibilityButtons();
        UpdateToolbarVisibilityButtons();
        foreach (var ae in ArchiveEditors)
            ae.PopulateAssetListAndComboBox();
    }

    private void useLegacyAssetIDFormatToolStripMenuItem_Click(object sender, EventArgs e)
    {
        useLegacyAssetIDFormatToolStripMenuItem.Checked = !useLegacyAssetIDFormatToolStripMenuItem.Checked;
        HexUIntTypeConverter.Legacy = useLegacyAssetIDFormatToolStripMenuItem.Checked;
    }

    private void persistentAssetNameRepositoryToolStripMenuItem_Click(object sender, EventArgs e)
    {
        persistentAssetNameRepositoryToolStripMenuItem.Checked = !persistentAssetNameRepositoryToolStripMenuItem.Checked;
        Program.NameRepository.Persistent = persistentAssetNameRepositoryToolStripMenuItem.Checked;
        if (!Program.NameRepository.Persistent)
            Program.NameRepository.Reset();
    }

    private void clearStaleAssetNamesToolStripMenuItem_Click(object sender, EventArgs e)
    {
        Program.NameRepository.Reset();
    }

    private void defaultToAllAssetsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        defaultToAllAssetsToolStripMenuItem.Checked = !defaultToAllAssetsToolStripMenuItem.Checked;
        ArchiveEditor.AlwaysListAllAssets = defaultToAllAssetsToolStripMenuItem.Checked;
    }

    private void dockTargetArchiveEditorToolStripMenuItem_Click(object sender, EventArgs e)
    {
        dockTargetArchiveEditorToolStripMenuItem.Checked = !dockTargetArchiveEditorToolStripMenuItem.Checked;
        AutoDockArchiveEditors = dockTargetArchiveEditorToolStripMenuItem.Checked;

        RefreshAssetListDock();
    }

    private void dockNewAssetEditorsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        dockNewAssetEditorsToolStripMenuItem.Checked = !dockNewAssetEditorsToolStripMenuItem.Checked;
        Program.EditorManager.AutoDockAssetEditors = dockNewAssetEditorsToolStripMenuItem.Checked;
    }

    private void openDockedEditorOnSelectionToolStripMenuItem_Click(object sender, EventArgs e)
    {
        openDockedEditorOnSelectionToolStripMenuItem.Checked = !openDockedEditorOnSelectionToolStripMenuItem.Checked;
        Program.EditorManager.AutoDockSelectedAssetEditors = openDockedEditorOnSelectionToolStripMenuItem.Checked;
    }

    private void enableAssetToolButtonsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        enableAssetToolButtonsToolStripMenuItem.Checked = !enableAssetToolButtonsToolStripMenuItem.Checked;
        InternalEditor.EnableAssetToolButtons = enableAssetToolButtonsToolStripMenuItem.Checked;
    }

    private void translucentToolStripMenuItem_Click(object sender, EventArgs e)
    {
        translucentToolStripMenuItem.Checked = !translucentToolStripMenuItem.Checked;
        TranslucentWhenOutOfFocus = translucentToolStripMenuItem.Checked;

        foreach (var ae in ArchiveEditors)
        {
            ae.Opacity = (TranslucentWhenOutOfFocus && !ae.OwnedForms.Any() && !ae.Focused) ? 0.5f : 1f;
        }
        Program.EditorManager.SetAllOpacity(TranslucentWhenOutOfFocus);
    }

    private void rotationGizmoLocalAxisToolStripMenuItem_Click(object sender, EventArgs e)
    {
        rotationGizmoLocalAxisToolStripMenuItem.Checked = !rotationGizmoLocalAxisToolStripMenuItem.Checked;
        gizmoManager.RotationGizmoLocalAxis = rotationGizmoLocalAxisToolStripMenuItem.Checked;
    }

    private void templatesPersistentShiniesToolStripMenuItem_Click(object sender, EventArgs e)
    {
        templatesPersistentShiniesToolStripMenuItem.Checked = !templatesPersistentShiniesToolStripMenuItem.Checked;
        AssetPKUP.persistentShinies = templatesPersistentShiniesToolStripMenuItem.Checked;
    }

    private void templatesChainPointMVPTsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        templatesChainPointMVPTsToolStripMenuItem.Checked = !templatesChainPointMVPTsToolStripMenuItem.Checked;
        AssetMVPT.chainPointMVPTs = templatesChainPointMVPTsToolStripMenuItem.Checked;
    }

    private void manageUserTemplatesToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (Program.UserTemplateManager == null || Program.UserTemplateManager.IsDisposed || Program.UserTemplateManager.Disposing)
            Program.UserTemplateManager = new UserTemplateManager();

        if (Program.UserTemplateManager.WindowState == FormWindowState.Minimized)
            Program.UserTemplateManager.WindowState = FormWindowState.Normal;

        if (!Program.UserTemplateManager.Visible)
            Program.UserTemplateManager.Show(this);
        Program.UserTemplateManager.Activate();
    }

    private void templateCaseToolStripMenuItem_Click(object sender, EventArgs e)
    {
        SetTemplateCase((TemplateNameCase)((ToolStripMenuItem)sender).Tag);
    }

    public void checkForUpdatesDailyToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (Program.AboutBox != null && !Program.AboutBox.IsDisposed && !Program.AboutBox.Disposing)
            Program.AboutBox.SetCheckForUpdatesOnStartup(checkForUpdatesDailyToolStripMenuItem.Checked);
    }

    public void discordRichPresenceToolStripMenuItem_Click(object sender, EventArgs e)
    {
        discordRichPresenceToolStripMenuItem.Checked = !discordRichPresenceToolStripMenuItem.Checked;
        DiscordRPCController.ToggleDiscordRichPresence(discordRichPresenceToolStripMenuItem.Checked);
    }

    private void ApplyIPSettings(IPSettings settings)
    {
        settingsAndProjectCoordinator.ApplySettings(
            settings,
            new MainFormSettingsWorkspaceTarget(this),
            Environment.GetCommandLineArgs(),
            File.Exists,
            ApplyProject);
    }

    private IPSettings SettingsFromCurrentInstance() =>
        settingsAndProjectCoordinator.CaptureSettings(new MainFormSettingsWorkspaceTarget(this));

    internal void SetCheckForUpdatesOnStartup(bool value)
    {
        if (checkForUpdatesDailyToolStripMenuItem.Checked != value)
            checkForUpdatesDailyToolStripMenuItem.Checked = value;
    }

    private void SetCreateBackupWhenSaving(bool? value)
    {
        ArchiveEditor.CreateBackupWhenSaving = value;
        alwaysCreateBackupToolStripMenuItem.Checked = value == true;
        neverCreateBackupToolStripMenuItem.Checked = value == false;
        askCreateBackupToolStripMenuItem.Checked = !value.HasValue;
    }

    private void SetReplaceAssetsOnPaste(bool? value)
    {
        ArchiveEditor.ReplaceAssetsOnPaste = value;
        alwaysReplaceAssetsOnPasteToolStripMenuItem.Checked = value == true;
        neverReplaceAssetsOnPasteToolStripMenuItem.Checked = value == false;
        askReplaceAssetsOnPasteToolStripMenuItem.Checked = !value.HasValue;
    }

    internal static bool IsPersistenceException(Exception ex) =>
        ex is IOException
            or UnauthorizedAccessException
            or SecurityException
            or NotSupportedException
            or ArgumentException
            or JsonException;

    internal static bool TryRunShutdownPersistenceStep(string stepName, Action action, Action<string> logError = null)
    {
        if (action == null)
            return true;

        try
        {
            action();
            return true;
        }
        catch (Exception ex) when (IsPersistenceException(ex))
        {
            logError?.Invoke($"Failed to {stepName} during shutdown: {ex.Message}");
            return false;
        }
    }

    internal static void PersistShutdownState(
        bool autoSaveProject,
        Action saveProject,
        Action saveSettings,
        Action saveNameRepository,
        Action<string> logError = null)
    {
        if (autoSaveProject)
            TryRunShutdownPersistenceStep("save project", saveProject, logError);

        TryRunShutdownPersistenceStep("save settings", saveSettings, logError);
        TryRunShutdownPersistenceStep("save name repository", saveNameRepository, logError);
    }

    internal static async Task OpenStartupArchiveCoreAsync(
        string archivePath,
        Func<string, CancellationToken, Task> addArchiveEditorAsync,
        Func<bool> isDisposedOrClosing,
        Action updateProjectStatusLabel,
        Action<Exception> onError,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(addArchiveEditorAsync);
        ArgumentNullException.ThrowIfNull(isDisposedOrClosing);

        try
        {
            await addArchiveEditorAsync(archivePath, cancellationToken);
            if (isDisposedOrClosing() || cancellationToken.IsCancellationRequested)
                return;

            updateProjectStatusLabel?.Invoke();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (!isDisposedOrClosing())
                onError?.Invoke(ex);
        }
    }

    private Task OpenStartupArchiveAsync(string archivePath, CancellationToken cancellationToken = default) =>
        OpenStartupArchiveCoreAsync(
            archivePath,
            (path, ct) => AddArchiveEditorAsync(path, cancellationToken: ct),
            () => IsDisposed || Disposing || IsShutdownRequested,
            SetProjectToolStripStatusLabel,
            ex => MessageBox.Show($"Unable to open archive \"{archivePath}\": {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error),
            cancellationToken);

    internal Task<WorkspaceActionStatus> OpenStartupArchiveWorkflowAsync(string archivePath) =>
        WorkspaceWorkflowCoordinator.RunStartupArchiveLoadAsync(
            lifecycleCoordinator,
            archivePath,
            OpenStartupArchiveAsync,
            isUiDisposed: () => IsDisposed || Disposing);

    internal static string SaveProjectToPath(
        string requestedPath,
        string defaultProjectPath,
        Func<ProjectJson> captureProject,
        Action<string, string> writeAllText = null,
        Action<string> createDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(captureProject);

        string targetPath = string.IsNullOrWhiteSpace(requestedPath)
            ? defaultProjectPath
            : requestedPath;

        string projectDirectory = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(projectDirectory))
            (createDirectory ?? (dir => Directory.CreateDirectory(dir)))(projectDirectory);

        string json = JsonConvert.SerializeObject(captureProject(), Formatting.Indented);
        (writeAllText ?? File.WriteAllText)(targetPath, json);
        return targetPath;
    }

    internal static bool TrySaveProject(
        string requestedPath,
        string defaultProjectPath,
        ref string currentProjectPath,
        Func<ProjectJson> captureProject,
        Action<string, string> writeAllText = null,
        Action<string> createDirectory = null,
        Action onSaved = null,
        Action<string, Exception> onError = null)
    {
        ArgumentNullException.ThrowIfNull(captureProject);

        string targetPath = string.IsNullOrWhiteSpace(requestedPath)
            ? defaultProjectPath
            : requestedPath;

        try
        {
            string savedPath = SaveProjectToPath(
                targetPath,
                defaultProjectPath,
                captureProject,
                writeAllText,
                createDirectory);

            currentProjectPath = savedPath;
            onSaved?.Invoke();
            return true;
        }
        catch (Exception ex) when (IsPersistenceException(ex))
        {
            onError?.Invoke(targetPath, ex);
            return false;
        }
    }

    private void SaveProject(string fileName)
    {
        currentProjectPath = SaveProjectToPath(fileName, PathToDefaultProject, FromCurrentInstance);
        SetProjectToolStripStatusLabel();
    }

    private bool TrySaveProjectInteractive(string fileName) =>
        TrySaveProject(
            fileName,
            PathToDefaultProject,
            ref currentProjectPath,
            FromCurrentInstance,
            onSaved: SetProjectToolStripStatusLabel,
            onError: (targetPath, ex) =>
            {
                if (!IsDisposed && !Disposing && !IsShutdownRequested)
                    MessageBox.Show($"Failed to save project \"{targetPath}\": {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            });

    public ProjectJson FromCurrentInstance() =>
        settingsAndProjectCoordinator.CaptureProject(new MainFormProjectWorkspaceTarget(this));

    private async Task ApplyProjectAsync(string projectPath, bool showEditors = true, CancellationToken cancellationToken = default)
    {
        try
        {
            if (ProjectJson.IsNetworkOrUncPath(projectPath))
            {
                if (!IsDisposed && !Disposing && !IsShutdownRequested && !cancellationToken.IsCancellationRequested)
                    MessageBox.Show(
                        $"Blocked loading project from network/UNC path \"{projectPath}\". Network paths are not allowed when loading projects.",
                        "Blocked Network Path",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                return;
            }

            string json = await File.ReadAllTextAsync(projectPath, cancellationToken);
            if (IsDisposed || Disposing || IsShutdownRequested || cancellationToken.IsCancellationRequested)
                return;

            ProjectJson project = JsonConvert.DeserializeObject<ProjectJson>(json);
            if (project == null)
                throw new InvalidDataException("Project file is empty or invalid.");

            currentProjectPath = projectPath;
            SetProjectToolStripStatusLabel();
            await ApplyProjectAsync(project, showEditors, cancellationToken);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (!IsDisposed && !Disposing && !IsShutdownRequested && !cancellationToken.IsCancellationRequested)
                MessageBox.Show($"Failed to load project \"{projectPath}\": {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ApplyProject(string projectPath, bool showEditors = true)
    {
        _ = ApplyStartupProjectWorkflowAsync(projectPath, showEditors);
    }

    internal Task<WorkspaceActionStatus> ApplyStartupProjectWorkflowAsync(string projectPath, bool showEditors = true) =>
        WorkspaceWorkflowCoordinator.RunStartupProjectLoadAsync(
            lifecycleCoordinator,
            projectPath,
            showEditors,
            ApplyProjectAsync,
            isUiDisposed: () => IsDisposed || Disposing);

    private async Task ApplyProjectAsync(ProjectJson project, bool showEditors = true, CancellationToken cancellationToken = default)
    {
        if (project == null)
            return;

        await settingsAndProjectCoordinator.ApplyProjectAsync(
            project,
            new MainFormProjectWorkspaceTarget(this),
            showEditors,
            File.Exists,
            cancellationToken);
    }

    internal static void ApplyProjectHiddenAssets(IEnumerable<ArchiveEditor> editors, IReadOnlyCollection<uint> hiddenAssetIDs)
    {
        SettingsAndProjectCoordinator.ApplyHiddenAssets(editors, hiddenAssetIDs);
    }

    private void SetProjectToolStripStatusLabel()
    {
        lastProjectStatusLabelWidth = toolStripStatusLabelProject.Width;
        StatusPathText.Set(toolStripStatusLabelProject, "Project: ", currentProjectPath);
    }
}
