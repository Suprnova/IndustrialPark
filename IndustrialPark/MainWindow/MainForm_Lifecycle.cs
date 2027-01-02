using IndustrialPark.Archives;
using IndustrialPark.SoundUtility;
using Newtonsoft.Json;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using IndustrialPark.Other;
using IndustrialPark.MainWindow.Other;
using IndustrialPark.MainWindow.Forms;

namespace IndustrialPark.MainWindow;

public partial class MainForm
{
    private void MainForm_Load(object sender, EventArgs e)
    {
        UpdateUserTemplateComboBox();

        ApplyIPSettings(settings);
        if (LiveFormGuard.IsLive(Program.AboutBox))
            Program.AboutBox.ApplySettings(settings);

        if (settings.ShowAboutOnStartup)
            Program.AboutBox = ToolWindowPresenter.ShowOrActivateSingleton(
                Program.AboutBox,
                () =>
                {
                    var aboutBox = new AboutBox();
                    aboutBox.ApplySettings(settings);
                    return aboutBox;
                },
                this);

        SetProjectToolStripStatusLabel();
        StartRenderer();
        UpdateTitleBar();
        ResetMouseCenter(null, null);
        UpdateInitialDockingArea();

        if (settings.CheckForUpdatesOnStartup)
            _ = CheckForUpdatesOnStartupAsync();
    }

    internal CancellationToken GetShutdownToken() =>
        lifecycleCoordinator?.GetShutdownToken() ?? new CancellationToken(canceled: true);

    private bool IsShutdownRequested => lifecycleCoordinator?.IsShutdownRequested ?? true;

    internal bool IsClosingOrShuttingDown =>
        lifecycleCoordinator != null &&
        (lifecycleCoordinator.IsClosingOrSaving || lifecycleCoordinator.IsShutdownRequested);

    private Task<WorkspaceActionStatus> RunUpdateCheckAsync(
        Func<CancellationToken, Task> action,
        Action<Exception> onError)
    {
        return lifecycleCoordinator.RunUpdateCheckAsync(
            action,
            isUiDisposed: () => IsDisposed || Disposing,
            onError: onError);
    }

    private Task CheckForUpdatesOnStartupAsync()
    {
        return RunUpdateCheckAsync(
            async ct =>
            {
                var status = await AutomaticUpdater.CheckForUpdatesAsync(true, ct, owner: this);
                if (status != UpdateStatus.Downloaded)
                    return;

                if (ct.IsCancellationRequested || IsDisposed || Disposing || IsShutdownRequested)
                {
                    AutomaticUpdater.DiscardPendingRelease();
                    return;
                }

                AutomaticUpdater.CloseForUpdate(this, lifecycleCoordinator, owner: this);
            },
            onError: ex => Program.Logger?.Log($"Failed to check for updates on startup: {ex.Message}"));
    }

    private UnsavedChangesPromptChoice PromptUnsavedChangesBeforeClosing()
    {
        DialogResult result = MessageBox.Show(
            ModalOwnerResolver.Resolve(this),
            "You appear to have unsaved changes in one of your Archive Editors. Do you wish to save them before closing?",
            "Warning",
            MessageBoxButtons.YesNoCancel,
            MessageBoxIcon.Warning);

        return result switch
        {
            DialogResult.Yes => UnsavedChangesPromptChoice.SaveAndClose,
            DialogResult.No => UnsavedChangesPromptChoice.CloseWithoutSaving,
            _ => UnsavedChangesPromptChoice.CancelClose
        };
    }

    private void MainForm_FormClosing(object sender, FormClosingEventArgs e)
    {
        CloseDecision decision = lifecycleCoordinator.EvaluateFormClosing(
            isOsShutdown: e.CloseReason == CloseReason.WindowsShutDown,
            hasUnsavedChanges: UnsavedChanges(),
            promptUser: PromptUnsavedChangesBeforeClosing);

        if (decision == CloseDecision.CancelClose || decision == CloseDecision.CancelAndWaitForPendingSave)
        {
            e.Cancel = true;
            return;
        }

        if (decision == CloseDecision.CancelAndRunDeferredSave)
        {
            e.Cancel = true;
            _ = lifecycleCoordinator.CompleteDeferredCloseSaveAsync(
                ct => SaveAllChangesAsync(ct),
                invokeClose: () =>
                {
                    if (!IsDisposed && !Disposing)
                        Close();
                },
                isUiDisposed: () => IsDisposed || Disposing,
                onError: ex =>
                {
                    if (!IsDisposed && !Disposing)
                        MessageBox.Show(ModalOwnerResolver.Resolve(this), $"Failed to save changes before closing: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                });
            return;
        }

        StopRenderer();
        ioCoordinator?.Cancel();
        ioCoordinator?.Dispose();
        lifecycleCoordinator?.CancelShutdown();
        statusBarTimer?.Stop();

        TextureIOHelper.closeConverter();

        PersistShutdownState(
            autoSaveProject: projectAutoSaveOnClosingToolStripMenuItem.Checked,
            saveProject: () => SaveProject(currentProjectPath),
            saveSettings: () =>
            {
                IPSettings settings = SettingsFromCurrentInstance();
                string settingsDirectory = Path.GetDirectoryName(PathToSettings);
                if (!string.IsNullOrEmpty(settingsDirectory))
                    Directory.CreateDirectory(settingsDirectory);
                File.WriteAllText(PathToSettings, JsonConvert.SerializeObject(settings, Formatting.Indented));
            },
            saveNameRepository: () => Program.NameRepository?.Save(),
            logError: message => Program.Logger?.Log(message));
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        CleanupMainFormSubscriptionsAndWindows();
        StopAndDisposeRenderer();
        DrainDownloadsAndDisposeVgmstream(lifecycleCoordinator, SoundUtility_vgmstream.Dispose);
        base.OnFormClosed(e);
        CompleteFormClosedLifecycle(
            lifecycleCoordinator,
            AutomaticUpdater.StartApplyUpdateProcess,
            onError: ex => MessageBox.Show("Failed to start the update: " + ex.Message, "Update Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
    }

    internal static void DrainDownloadsAndDisposeVgmstream(
        MainFormAsyncLifecycleCoordinator coordinator,
        Action disposeVgmstream,
        TimeSpan? timeout = null)
    {
        try
        {
            coordinator?.CancelAndDrainDownloads(timeout);
        }
        catch (OperationCanceledException)
        {
        }
        catch (TimeoutException)
        {
        }
        finally
        {
            disposeVgmstream?.Invoke();
        }
    }

    internal static void CompleteFormClosedLifecycle(
        MainFormAsyncLifecycleCoordinator coordinator,
        Action<string> launchUpdater,
        Action<Exception> onError = null)
    {
        if (coordinator == null)
            return;

        try
        {
            coordinator.TryLaunchPendingUpdate(launchUpdater, onError);
        }
        finally
        {
            coordinator.Dispose();
        }
    }

    internal void CleanupMainFormSubscriptionsAndWindows()
    {
        MainFormStartupTeardownCoordinator.RunTeardown(
        [
            () => statusBarTimer?.Stop(),
            () => renderWakeupTimer?.Stop(),
            () => ioCoordinator?.Cancel(),
            () => ioCoordinator?.Dispose(),
            () =>
            {
                if (Program.UndoBuffer != null)
                {
                    Program.UndoBuffer.Changed -= UpdateToolbarUndoButtons;
                    Program.UndoBuffer.ActionUndone -= OnUndoOrRedoAction;
                    Program.UndoBuffer.ActionRedone -= OnUndoOrRedoAction;
                    if (undoBoxChangedHandler != null)
                    {
                        Program.UndoBuffer.Changed -= undoBoxChangedHandler;
                        undoBoxChangedHandler = null;
                    }
                }
            },
            () =>
            {
                if (Program.Logger != null)
                {
                    if (loggerOutputHandler != null)
                    {
                        Program.Logger.Unsubscribe(loggerOutputHandler);
                        loggerOutputHandler = null;
                    }
                    if (loggerEntryLoggedHandler != null)
                    {
                        Program.Logger.EntryLogged -= loggerEntryLoggedHandler;
                        loggerEntryLoggedHandler = null;
                    }
                    if (loggerClearedHandler != null)
                    {
                        Program.Logger.Cleared -= loggerClearedHandler;
                        loggerClearedHandler = null;
                    }
                }
            },
            () =>
            {
                if (undoBox != null)
                {
                    if (!undoBox.IsDisposed)
                        undoBox.Dispose();
                    undoBox = null;
                }
            },
            () =>
            {
                if (loggerBox != null)
                {
                    if (loggerBoxVisibleChangedHandler != null)
                    {
                        loggerBox.VisibleChanged -= loggerBoxVisibleChangedHandler;
                        loggerBoxVisibleChangedHandler = null;
                    }
                    if (!loggerBox.IsDisposed)
                        loggerBox.Dispose();
                    loggerBox = null;
                }
                loggerSyncCoordinator = null;
            },
            () =>
            {
                if (soakResultsBox != null)
                {
                    if (!soakResultsBox.IsDisposed)
                        soakResultsBox.Dispose();
                    soakResultsBox = null;
                }
            },
            () =>
            {
                if (markerConnector != null)
                {
                    if (!markerConnector.IsDisposed)
                        markerConnector.Dispose();
                    markerConnector = null;
                }
            },
            Program.DisposeSingletonForms,
            DisposeToolbarAssetTypeChooser,
            DiscordRPCController.CleanupResources
        ]);
    }

    private void OnUndoOrRedoAction(Undo.Actions.MultiAction _) => gizmoManager?.InvalidatePlacementCache();
}
