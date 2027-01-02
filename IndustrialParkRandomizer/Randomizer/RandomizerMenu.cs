using IndustrialPark.ArchiveEditors;
using IndustrialPark.Other.Async;
using IndustrialParkRandomizer.Helpers;
using IndustrialParkRandomizer.Properties;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using IndustrialPark.Other;
using IndustrialPark.AssetEditors;
using IndustrialPark.MainWindow.Other;
using IndustrialPark.MainWindow;
using MessageBox = IndustrialPark.Other.MessageBox;
using ProgressBar = IndustrialPark.MainWindow.Forms.ProgressBar;

namespace IndustrialPark.Randomizer;

public partial class RandomizerMenu : Form
{
    private const string HelpWikiUrl = "https://www.heavyironmodding.org/wiki/Randomizer";

    private readonly MainFormAsyncLifecycleCoordinator lifecycleCoordinator = new();
    private readonly RandomizerRunCoordinator runCoordinator;
    private readonly RandomizerUpdateCoordinator updateCoordinator;
    private ProgressBar activeProgressBar;
    private Randomizer randomizer;
    private RandomizerStartupNotice pendingStartupNotice;
    private Randomizer_JSON_Settings pendingStartupSettings;
    private string heavyModManagerPath;
    private string mainDolPath = "";
    private bool programIsChangingStuff;

    private string pathToSettings => Path.Combine(MainForm.PathToUserFolder, "randomizer_settings.json");
    private bool IsUiUnavailable => IsDisposed || Disposing || lifecycleCoordinator.IsShutdownRequested;

    public RandomizerMenu()
    {
        runCoordinator = new RandomizerRunCoordinator(lifecycleCoordinator);
        updateCoordinator = new RandomizerUpdateCoordinator(lifecycleCoordinator);
        InitializeComponent();

        RandomizerSettingsLoadResult loadResult = RandomizerSettingsStore.LoadMenuSettings(pathToSettings);
        heavyModManagerPath = loadResult.Settings.heavyModManagerPath;
        checkForUpdatesOnStartupToolStripMenuItem.Checked = loadResult.Settings.checkForUpdatesOnStartup;
        pendingStartupNotice = RandomizerMenuStatePresenter.ClassifyStartupNotice(loadResult);
        pendingStartupSettings = loadResult.Settings;

        randomizer = new Randomizer(0);
        randomizer.RandomSeed();
        UpdateInterfaceFromRandomizer();
    }

    private void RandomizerMenu_Load(object sender, EventArgs e)
    {
        Text = $"Industrial Park Randomizer v{Randomizer.currVersion}";
        PropertyGridNavigationHelper.SelectFirstProperty(propertyGridSettings.SelectedGridItem);

        if (checkForUpdatesOnStartupToolStripMenuItem.Checked)
            _ = updateCoordinator.CheckForUpdatesOnStartupAsync(
                ct => AutomaticUpdater.CheckForUpdatesAsync(true, ct, owner: this),
                AutomaticUpdater.DiscardPendingRelease,
                () => AutomaticUpdater.CloseForUpdate(this, lifecycleCoordinator, owner: this),
                isUiDisposed: () => IsDisposed || Disposing,
                onError: ex => Debug.WriteLine($"Failed to check for updates on startup: {ex.Message}"));
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        RandomizerStartupNotice notice = pendingStartupNotice;
        Randomizer_JSON_Settings startupSettings = pendingStartupSettings;
        pendingStartupNotice = null;
        pendingStartupSettings = null;
        if (!IsUiUnavailable)
            WinFormsRandomizerHost.ShowStartupNotice(this, notice, pathToSettings, startupSettings);
    }

    private void RandomizerMenu_FormClosing(object sender, FormClosingEventArgs e)
    {
        switch (RandomizerMenuClosePolicy.EvaluateCloseAction(runCoordinator.IsRunning, e.CloseReason))
        {
            case RandomizerCloseAction.CancelRunAndDeferClose:
                e.Cancel = true;
                lifecycleCoordinator.BeginDeferredClose();
                runCoordinator.RequestCancel();
                return;
            case RandomizerCloseAction.CancelRunAndAllowClose:
                runCoordinator.RequestCancel();
                break;
        }

        lifecycleCoordinator.MarkClosing();
        lifecycleCoordinator.CancelShutdown();
        CloseProgressBarSafe(Interlocked.Exchange(ref activeProgressBar, null));

        var settings = new Randomizer_JSON_Settings
        {
            checkForUpdatesOnStartup = checkForUpdatesOnStartupToolStripMenuItem.Checked,
            heavyModManagerPath = heavyModManagerPath
        };
        RandomizerIoResult saveResult = RandomizerSettingsStore.SaveMenuSettings(pathToSettings, settings);
        if (!saveResult.Succeeded)
            Debug.WriteLine($"Failed to save randomizer settings on close: {saveResult.ErrorMessage}");
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        CloseProgressBarSafe(Interlocked.Exchange(ref activeProgressBar, null));
        lifecycleCoordinator.TryLaunchPendingUpdate(
            AutomaticUpdater.StartApplyUpdateProcess,
            onError: ex => WinFormsRandomizerHost.ShowErrorWithLiveOwner(this, "Failed to start the update: " + ex.Message, "Update Error"));
        lifecycleCoordinator.Dispose();
        base.OnFormClosed(e);
    }

    private void setHeavyModManagerPathToolStripMenuItem_Click(object sender, EventArgs e)
    {
        string path = WinFormsRandomizerHost.ShowOpenFileDialog(this, "HeavyModManager.exe|HeavyModManager.exe");
        if (path != null) { heavyModManagerPath = path; UpdateInterfaceFromRandomizer(); }
    }

    private void radioButtonHmm_CheckedChanged(object sender, EventArgs e)
    {
        if (radioButtonHmm.Checked) ApplyModeSelection(isHmm: true);
    }

    private void radioButtonFiles_CheckedChanged(object sender, EventArgs e)
    {
        if (radioButtonFiles.Checked) ApplyModeSelection(isHmm: false);
    }

    private void ApplyModeSelection(bool isHmm)
    {
        if (isHmm) radioButtonFiles.Checked = false; else radioButtonHmm.Checked = false;
        buttonSelectMainFiles.Enabled = !isHmm;
        UpdateInterfaceFromRandomizer();
    }

    private void buttonSelectMainFiles_Click(object sender, EventArgs e)
    {
        string path = WinFormsRandomizerHost.ShowOpenFileDialog(this, "main.dol|main.dol", "Select main.dol on your extracted files sys folder");
        if (path != null) { mainDolPath = path; UpdateInterfaceFromRandomizer(); }
    }

    private void ButtonRandomSeed_Click(object sender, EventArgs e) { randomizer.RandomSeed(); UpdateInterfaceFromRandomizer(); }

    private void TextBox1_TextChanged(object sender, EventArgs e)
    {
        if (programIsChangingStuff) return;
        randomizer.SetSeed(textBoxSeed.Text);
        UpdateInterfaceFromRandomizer();
    }

    private async void buttonPerform_Click(object sender, EventArgs e)
    {
        if (runCoordinator.IsRunning || lifecycleCoordinator.IsClosingOrSaving || IsUiUnavailable)
            return;

        bool completionDialogShown = false;
        try
        {
            RandomizerLaunchPlanResult planResult = RandomizerLaunchPlanner.CreatePlan(
                randomizer, radioButtonHmm.Checked, heavyModManagerPath, mainDolPath);
            if (!planResult.Succeeded)
            {
                MessageBox.Show(this, planResult.ErrorMessage, "Cannot Start Randomizer", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            RandomizerLaunchPlan plan = planResult.Plan;
            if (!plan.IsHmm && plan.UnsupportedCodes.Count != 0)
                MessageBox.Show(this, $"The following will not be applied:\n{string.Join(", ", plan.UnsupportedCodes)}");

            UpdateStatus? preflightUpdateStatus = null;
            RandomizerRunResult runResult = await runCoordinator.RunAsync(
                executeRandomizer: (progressBar, ct) => randomizer.PerformWithResult(
                    plan.BackupDir, plan.DestinationDir, progressBar,
                    new WinFormsRandomizerHost(owner: this, cancellationToken: ct, preflightEditorFilesUpdateStatus: preflightUpdateStatus), ct),
                writeOutputs: result => RandomizerRunCoordinator.TryWriteOutputs(
                    result, plan.IsHmm, plan.Mod, plan.ModDir, plan.DestinationDir, plan.GameIniName),
                createCancellableProgress: runCts =>
                {
                    var progressBar = new ProgressBar("Randomizing...", runCts);
                    activeProgressBar = progressBar;
                    progressBar.Show(this);
                    return progressBar;
                },
                closeProgress: progressBar => CloseProgressBarSafe(progressBar as ProgressBar),
                setUiEnabled: enabled => UiThreadMarshaler.Invoke(this, () => Enabled = enabled, lifecycleCoordinator.GetShutdownToken()),
                onCompleted: result => UiThreadMarshaler.Invoke(
                    this, () => completionDialogShown = HandleRunCompleted(result), lifecycleCoordinator.GetShutdownToken()),
                isUiDisposed: () => IsDisposed || Disposing,
                isCloseDeferred: () => lifecycleCoordinator.IsClosingOrSaving,
                preflightAsync: async ct =>
                {
                    UpdateStatus status = await new WinFormsRandomizerHost(owner: this, cancellationToken: ct).CheckForUpdatesOnEditorFilesAsync(ct);
                    preflightUpdateStatus = status;
                    return RandomizerRunCoordinator.MapEditorFilesPreflightStatus(status);
                });

            if (!completionDialogShown && runResult?.Status == RandomizerRunStatus.Failed)
                HandleRunCompleted(runResult);
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException) { }
        catch (Exception ex)
        {
            CloseProgressBarSafe(Interlocked.Exchange(ref activeProgressBar, null));
            if (!IsUiUnavailable && !lifecycleCoordinator.IsClosingOrSaving)
            {
                Enabled = true;
                ShowDialogMessage(RandomizerMenuStatePresenter.CreateRunResultDialog(
                    RandomizerRunResult.Failed($"Randomization failed: {ex.Message}", ex)));
                Activate();
            }
        }
        finally
        {
            try { lifecycleCoordinator.CompleteDeferredClose(Close, isUiDisposed: () => IsDisposed || Disposing); }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException) { }
            catch (Exception ex) { Debug.WriteLine($"Failed to complete deferred close: {ex.Message}"); }
        }
    }

    private void CloseProgressBarSafe(ProgressBar progressBar)
    {
        if (progressBar == null) return;
        Interlocked.CompareExchange(ref activeProgressBar, null, progressBar);
        WinFormsRandomizerHost.CloseProgressBarSafe(this, progressBar);
    }

    private bool HandleRunCompleted(RandomizerRunResult result)
    {
        if (result == null || lifecycleCoordinator.IsClosingOrSaving || IsUiUnavailable)
            return false;

        UpdateInterfaceFromRandomizer();
        RandomizerDialogMessage dialog = RandomizerMenuStatePresenter.CreateRunResultDialog(result);
        if (dialog == null) return false;

        ShowDialogMessage(dialog);
        Activate();
        return true;
    }

    private void ShowDialogMessage(RandomizerDialogMessage dialog)
    {
        if (dialog != null && !IsUiUnavailable) WinFormsRandomizerHost.ShowDialogMessage(this, dialog);
    }

    internal static ProcessStartInfo CreateHelpProcessStartInfo(string url = HelpWikiUrl) => new(url) { UseShellExecute = true };

    private void ButtonHelp_Click(object sender, EventArgs e)
    {
        try { using (Process.Start(CreateHelpProcessStartInfo())) { } }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            MessageBox.Show(this, $"Failed to open link:\n{ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void buttonReset_Click(object sender, EventArgs e) { randomizer = new Randomizer(comboBoxGame.SelectedIndex); randomizer.SetSeed(textBoxSeed.Text); UpdateInterfaceFromRandomizer(); }

    private void ButtonClear_Click(object sender, EventArgs e) { randomizer.settings.SetAllFalse(); UpdateInterfaceFromRandomizer(); }

    private void SaveToolStripMenuItem_Click(object sender, EventArgs e)
    {
        string path = WinFormsRandomizerHost.ShowSaveFileDialog(this, "JSON Files|*.json|All files|*.*");
        if (path == null) return;
        RandomizerIoResult saveResult = RandomizerSettingsStore.SavePreset(path, randomizer);
        if (!saveResult.Succeeded)
            MessageBox.Show(this, saveResult.ErrorMessage, "Save Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    private void LoadToolStripMenuItem_Click(object sender, EventArgs e)
    {
        string path = WinFormsRandomizerHost.ShowOpenFileDialog(this, "JSON Files|*.json|All files|*.*");
        if (path == null) return;
        RandomizerPresetLoadResult loadResult = RandomizerSettingsStore.LoadPreset(path);
        if (loadResult.Succeeded) { randomizer = loadResult.Preset; UpdateInterfaceFromRandomizer(); }
        else MessageBox.Show(this, loadResult.ErrorMessage, "Load Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    private void UpdateInterfaceFromRandomizer()
    {
        if (IsDisposed || Disposing) return;
        if (InvokeRequired) { UiThreadMarshaler.Invoke(this, UpdateInterfaceFromRandomizer, lifecycleCoordinator.GetShutdownToken()); return; }

        programIsChangingStuff = true;
        try
        {
            RandomizerMenuViewState state = RandomizerMenuStatePresenter.BuildViewState(
                randomizer.game, comboBoxGame.Items.Count, radioButtonHmm.Checked,
                heavyModManagerPath, mainDolPath, randomizer.seedText, randomizer.seed);

            if (state.SelectedGameIndex.HasValue)
                comboBoxGame.SelectedIndex = state.SelectedGameIndex.Value;

            labelHmmPath.Text = state.PathStatusText;
            buttonPerform.Enabled = state.CanRun;
            textBoxSeed.Text = state.SeedText;
            labelSeed.Text = state.SeedLabelText;

            DynamicTypeDescriptor dt = new DynamicTypeDescriptor(randomizer.settings.GetType());
            randomizer.settings.SetDynamicProperties(dt, comboBoxGame.SelectedIndex);
            propertyGridSettings.SelectedObject = dt.FromComponent(randomizer.settings);
        }
        finally { programIsChangingStuff = false; }
    }

    private void CheckForUpdatesOnStartupToolStripMenuItem_Click(object sender, EventArgs e) =>
        checkForUpdatesOnStartupToolStripMenuItem.Checked = !checkForUpdatesOnStartupToolStripMenuItem.Checked;

    private async void CheckForUpdatesNowToolStripMenuItem_Click(object sender, EventArgs e) =>
        await updateCoordinator.CheckForUpdatesNowAsync(
            ct => AutomaticUpdater.CheckForUpdatesNowAsync(this, ct, lifecycleCoordinator),
            isUiDisposed: () => IsDisposed || Disposing,
            showDialog: ShowDialogMessage);

    internal static string GetSelectedPropertyDescription(SelectedGridItemChangedEventArgs e) => GetSelectedPropertyDescription(e?.NewSelection);

    internal static string GetSelectedPropertyDescription(GridItem selection) => selection?.PropertyDescriptor?.Description ?? string.Empty;

    private void propertyGridAsset_SelectedGridItemChanged(object sender, SelectedGridItemChangedEventArgs e) => richTextBoxHelp.Text = GetSelectedPropertyDescription(e);

    private void comboBoxGame_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (programIsChangingStuff) return;
        randomizer.game = comboBoxGame.SelectedIndex;
        randomizer.settings.ResetToDefault(randomizer.game);
        UpdateInterfaceFromRandomizer();
    }

    private async void checkForUpdatesOnEditorFilesToolStripMenuItem_Click(object sender, EventArgs e) =>
        await updateCoordinator.CheckForUpdatesOnEditorFilesAsync(
            ct => AutomaticUpdater.CheckForUpdatesOnEditorFilesAsync(true, ct, owner: this),
            isUiDisposed: () => IsDisposed || Disposing,
            showDialog: ShowDialogMessage);

    private void toolStripMenuItemHelp_Click(object sender, EventArgs e) => MessageBox.Show(this, Resources.HelpText, "Industrial Park Randomizer", MessageBoxButtons.OK);

    private void propertyGridSettings_PropertyValueChanged(object s, PropertyValueChangedEventArgs e) => propertyGridSettings.Refresh();
}
