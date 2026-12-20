using IndustrialPark.ArchiveEditors;
using IndustrialPark.Async;
using IndustrialParkRandomizer.Helpers;
using IndustrialParkRandomizer.Properties;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace IndustrialPark.Randomizer
{
    public partial class RandomizerMenu : Form
    {
        private const string HelpWikiUrl = "https://www.heavyironmodding.org/wiki/Randomizer";

        private readonly MainFormAsyncLifecycleCoordinator lifecycleCoordinator = new();
        private readonly RandomizerRunCoordinator runCoordinator;
        private ProgressBar activeProgressBar;
        private Randomizer randomizer;
        private string pathToSettings => Path.Combine(MainForm.PathToUserFolder, "randomizer_settings.json");
        private string heavyModManagerPath;
        private string mainDolPath;

        public RandomizerMenu()
        {
            runCoordinator = new RandomizerRunCoordinator(lifecycleCoordinator);
            InitializeComponent();

            RandomizerSettingsLoadResult loadResult = RandomizerSettingsStore.LoadMenuSettings(pathToSettings);
            heavyModManagerPath = loadResult.Settings.heavyModManagerPath;
            checkForUpdatesOnStartupToolStripMenuItem.Checked = loadResult.Settings.checkForUpdatesOnStartup;

            if (loadResult.IsFirstRun)
            {
                MessageBox.Show("It appears this is your first time using Industrial Park's Randomizer.\nPlease consult the documentation on the Heavy Iron Modding Wiki to understand how to use the tool if you haven't already.");

                RandomizerIoResult saveResult = RandomizerSettingsStore.SaveMenuSettings(pathToSettings, loadResult.Settings);
                if (!saveResult.Succeeded)
                    Debug.WriteLine($"Failed to initialize randomizer settings: {saveResult.ErrorMessage}");
            }
            else if (!loadResult.Succeeded)
            {
                MessageBox.Show(loadResult.ErrorMessage, "Settings Warning", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }

            mainDolPath = "";

            randomizer = new Randomizer(0);
            randomizer.RandomSeed();
            UpdateInterfaceFromRandomizer();
        }

        private void RandomizerMenu_Load(object sender, EventArgs e)
        {
            Text = $"Industrial Park Randomizer v{Randomizer.currVersion}";

            InternalEditor.SelectFirstProperty(propertyGridSettings.SelectedGridItem);

            if (checkForUpdatesOnStartupToolStripMenuItem.Checked)
                _ = CheckForUpdatesOnStartupAsync();
        }

        private System.Threading.Tasks.Task CheckForUpdatesOnStartupAsync()
        {
            return lifecycleCoordinator.RunUpdateCheckAsync(
                async ct =>
                {
                    UpdateStatus status = await AutomaticUpdater.CheckForUpdatesAsync(true, ct, owner: this);
                    if (status != UpdateStatus.Downloaded)
                        return;

                    if (ct.IsCancellationRequested || IsDisposed || Disposing || lifecycleCoordinator.IsShutdownRequested)
                    {
                        AutomaticUpdater.DiscardPendingRelease();
                        return;
                    }

                    AutomaticUpdater.CloseForUpdate(this, lifecycleCoordinator, owner: this);
                },
                isUiDisposed: () => IsDisposed || Disposing,
                onError: ex => System.Diagnostics.Debug.WriteLine($"Failed to check for updates on startup: {ex.Message}"));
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

                case RandomizerCloseAction.AllowClose:
                default:
                    break;
            }

            lifecycleCoordinator.MarkClosing();
            lifecycleCoordinator.CancelShutdown();
            CloseProgressBarSafe(Interlocked.Exchange(ref activeProgressBar, null));
            RandomizerIoResult saveResult = RandomizerSettingsStore.SaveMenuSettings(
                pathToSettings,
                new Randomizer_JSON_Settings
                {
                    checkForUpdatesOnStartup = checkForUpdatesOnStartupToolStripMenuItem.Checked,
                    heavyModManagerPath = heavyModManagerPath
                });
            if (!saveResult.Succeeded)
                Debug.WriteLine($"Failed to save randomizer settings on close: {saveResult.ErrorMessage}");
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            CloseProgressBarSafe(Interlocked.Exchange(ref activeProgressBar, null));
            lifecycleCoordinator.TryLaunchPendingUpdate(
                AutomaticUpdater.StartApplyUpdateProcess,
                onError: ex => MessageBox.Show("Failed to start the update: " + ex.Message, "Update Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
            lifecycleCoordinator.Dispose();
            base.OnFormClosed(e);
        }

        private void setHeavyModManagerPathToolStripMenuItem_Click(object sender, EventArgs e)
        {
            using var openFile = new OpenFileDialog()
            {
                Filter = "HeavyModManager.exe|HeavyModManager.exe"
            };

            if (openFile.ShowDialog() == DialogResult.OK)
            {
                heavyModManagerPath = openFile.FileName;
                UpdateInterfaceFromRandomizer();
            }
        }

        private void radioButtonHmm_CheckedChanged(object sender, EventArgs e)
        {
            if (radioButtonHmm.Checked)
            {
                radioButtonFiles.Checked = false;
                buttonSelectMainFiles.Enabled = false;
                UpdateInterfaceFromRandomizer();
            }
        }

        private void radioButtonFiles_CheckedChanged(object sender, EventArgs e)
        {
            if (radioButtonFiles.Checked)
            {
                radioButtonHmm.Checked = false;
                buttonSelectMainFiles.Enabled = true;
                UpdateInterfaceFromRandomizer();
            }
        }

        private void buttonSelectMainFiles_Click(object sender, EventArgs e)
        {
            using var openFile = new OpenFileDialog()
            {
                Filter = "main.dol|main.dol",
                Title = "Select main.dol on your extracted files sys folder"
            };

            if (openFile.ShowDialog() == DialogResult.OK)
            {
                mainDolPath = openFile.FileName;
                UpdateInterfaceFromRandomizer();
            }
        }

        private void ButtonRandomSeed_Click(object sender, EventArgs e)
        {
            randomizer.RandomSeed();
            UpdateInterfaceFromRandomizer();
        }

        private void TextBox1_TextChanged(object sender, EventArgs e)
        {
            if (!programIsChangingStuff)
            {
                randomizer.SetSeed(textBoxSeed.Text);
                UpdateInterfaceFromRandomizer();
            }
        }

        private async void buttonPerform_Click(object sender, EventArgs e)
        {
            if (runCoordinator.IsRunning || lifecycleCoordinator.IsClosingOrSaving || IsDisposed || Disposing || lifecycleCoordinator.IsShutdownRequested)
                return;

            RandomizerLaunchPlanResult planResult = RandomizerLaunchPlanner.CreatePlan(
                randomizer,
                radioButtonHmm.Checked,
                heavyModManagerPath,
                mainDolPath);

            if (!planResult.Succeeded)
            {
                MessageBox.Show(this, planResult.ErrorMessage, "Cannot Start Randomizer", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            RandomizerLaunchPlan plan = planResult.Plan;
            if (!plan.IsHmm && plan.UnsupportedCodes.Count != 0)
                MessageBox.Show(this, $"The following will not be applied:\n{string.Join(", ", plan.UnsupportedCodes)}");

            UpdateStatus? preflightUpdateStatus = null;

            try
            {
                await runCoordinator.RunAsync(
                    executeRandomizer: (progressBar, ct) =>
                    {
                        var host = new WinFormsRandomizerHost(
                            owner: this,
                            cancellationToken: ct,
                            preflightEditorFilesUpdateStatus: preflightUpdateStatus);
                        return randomizer.PerformWithResult(plan.BackupDir, plan.DestinationDir, progressBar, host, ct);
                    },
                    writeOutputs: result => RandomizerRunCoordinator.TryWriteOutputs(
                        result,
                        plan.IsHmm,
                        plan.Mod,
                        plan.ModDir,
                        plan.DestinationDir,
                        plan.GameIniName),
                    createCancellableProgress: runCts =>
                    {
                        var progressBar = new ProgressBar("Randomizing...", runCts);
                        activeProgressBar = progressBar;
                        progressBar.Show(this);
                        return progressBar;
                    },
                    closeProgress: progressBar => CloseProgressBarSafe(progressBar as ProgressBar),
                    setUiEnabled: enabled => UiThreadMarshaler.Invoke(
                        this,
                        () => Enabled = enabled,
                        lifecycleCoordinator.GetShutdownToken()),
                    onCompleted: result => UiThreadMarshaler.Invoke(
                        this,
                        () => HandleRunCompleted(result),
                        lifecycleCoordinator.GetShutdownToken()),
                    isUiDisposed: () => IsDisposed || Disposing,
                    isCloseDeferred: () => lifecycleCoordinator.IsClosingOrSaving,
                    preflightAsync: async ct =>
                    {
                        var preflightHost = new WinFormsRandomizerHost(owner: this, cancellationToken: ct);
                        UpdateStatus status = await preflightHost.CheckForUpdatesOnEditorFilesAsync(ct);
                        preflightUpdateStatus = status;
                        return RandomizerRunCoordinator.MapEditorFilesPreflightStatus(status);
                    });
            }
            finally
            {
                lifecycleCoordinator.CompleteDeferredClose(
                    invokeClose: Close,
                    isUiDisposed: () => IsDisposed || Disposing);
            }
        }

        private void CloseProgressBarSafe(ProgressBar progressBar)
        {
            if (progressBar == null)
                return;

            Interlocked.CompareExchange(ref activeProgressBar, null, progressBar);

            void CloseAndDispose()
            {
                if (progressBar.IsDisposed)
                    return;

                try
                {
                    if (progressBar.IsHandleCreated)
                        progressBar.Close();
                }
                catch (ObjectDisposedException)
                {
                }
                catch (InvalidOperationException)
                {
                }

                try
                {
                    progressBar.Dispose();
                }
                catch (ObjectDisposedException)
                {
                }
            }

            if (!UiThreadMarshaler.Invoke(progressBar, CloseAndDispose) &&
                !UiThreadMarshaler.Invoke(this, CloseAndDispose) &&
                !progressBar.IsDisposed &&
                !progressBar.InvokeRequired)
            {
                CloseAndDispose();
            }
        }

        private void HandleRunCompleted(RandomizerRunResult result)
        {
            if (result == null || lifecycleCoordinator.IsClosingOrSaving || IsDisposed || Disposing || lifecycleCoordinator.IsShutdownRequested)
                return;

            UpdateInterfaceFromRandomizer();

            switch (result.Status)
            {
                case RandomizerRunStatus.Succeeded:
                    MessageBox.Show(result.Message, "Randomization Complete",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    Activate();
                    break;
                case RandomizerRunStatus.Canceled:
                    MessageBox.Show(
                        string.IsNullOrEmpty(result.Message) ? "Randomization was canceled." : result.Message,
                        "Randomization Canceled",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    Activate();
                    break;
                case RandomizerRunStatus.Failed:
                    MessageBox.Show(
                        string.IsNullOrEmpty(result.Message) ? "Randomization failed." : result.Message,
                        "Randomization Error",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                    Activate();
                    break;
            }
        }

        internal static ProcessStartInfo CreateHelpProcessStartInfo(string url = HelpWikiUrl) =>
            new ProcessStartInfo(url) { UseShellExecute = true };

        private void ButtonHelp_Click(object sender, EventArgs e)
        {
            try
            {
                using (Process.Start(CreateHelpProcessStartInfo())) { }
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                MessageBox.Show($"Failed to open link:\n{ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void buttonReset_Click(object sender, EventArgs e)
        {
            randomizer = new Randomizer(comboBoxGame.SelectedIndex);
            randomizer.SetSeed(textBoxSeed.Text);
            UpdateInterfaceFromRandomizer();
        }

        private void ButtonClear_Click(object sender, EventArgs e)
        {
            randomizer.settings.SetAllFalse();
            UpdateInterfaceFromRandomizer();
        }

        private void SaveToolStripMenuItem_Click(object sender, EventArgs e)
        {
            using (SaveFileDialog saveFile = new SaveFileDialog()
            {
                Filter = "JSON Files|*.json|All files|*.*"
            })
                if (saveFile.ShowDialog(this) == DialogResult.OK)
                {
                    RandomizerIoResult saveResult = RandomizerSettingsStore.SavePreset(saveFile.FileName, randomizer);
                    if (!saveResult.Succeeded)
                        MessageBox.Show(this, saveResult.ErrorMessage, "Save Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
        }

        private void LoadToolStripMenuItem_Click(object sender, EventArgs e)
        {
            using (OpenFileDialog openFile = new OpenFileDialog()
            {
                Filter = "JSON Files|*.json|All files|*.*"
            })
                if (openFile.ShowDialog(this) == DialogResult.OK)
                {
                    RandomizerPresetLoadResult loadResult = RandomizerSettingsStore.LoadPreset(openFile.FileName);
                    if (loadResult.Succeeded)
                    {
                        randomizer = loadResult.Preset;
                        UpdateInterfaceFromRandomizer();
                    }
                    else
                    {
                        MessageBox.Show(this, loadResult.ErrorMessage, "Load Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }
        }

        private bool programIsChangingStuff = false;

        private void UpdateInterfaceFromRandomizer()
        {
            if (IsDisposed || Disposing)
                return;

            if (InvokeRequired)
            {
                UiThreadMarshaler.Invoke(this, UpdateInterfaceFromRandomizer, lifecycleCoordinator.GetShutdownToken());
                return;
            }
            programIsChangingStuff = true;

            if (randomizer.game >= 0 && randomizer.game < comboBoxGame.Items.Count)
                comboBoxGame.SelectedIndex = randomizer.game;

            if (radioButtonHmm.Checked)
            {
                if (!string.IsNullOrEmpty(heavyModManagerPath) && File.Exists(heavyModManagerPath))
                {
                    labelHmmPath.Text = "Heavy Mod Manager path: " + Path.GetDirectoryName(heavyModManagerPath);
                    buttonPerform.Enabled = true;
                }
                else
                {
                    labelHmmPath.Text = "Heavy Mod Manager path not set";
                    buttonPerform.Enabled = false;
                }
            }
            else
            {
                if (!string.IsNullOrEmpty(mainDolPath) && File.Exists(mainDolPath))
                {
                    labelHmmPath.Text = "sys folder path: " + Path.GetDirectoryName(mainDolPath);
                    buttonPerform.Enabled = true;
                }
                else
                {
                    labelHmmPath.Text = "sys folder path not set";
                    buttonPerform.Enabled = false;
                }
            }

            textBoxSeed.Text = randomizer.seedText;
            labelSeed.Text = "Seed: " + randomizer.seed.ToString();

            DynamicTypeDescriptor dt = new DynamicTypeDescriptor(randomizer.settings.GetType());
            randomizer.settings.SetDynamicProperties(dt, comboBoxGame.SelectedIndex);
            propertyGridSettings.SelectedObject = dt.FromComponent(randomizer.settings);

            programIsChangingStuff = false;
        }

        private void CheckForUpdatesOnStartupToolStripMenuItem_Click(object sender, EventArgs e)
        {
            checkForUpdatesOnStartupToolStripMenuItem.Checked = !checkForUpdatesOnStartupToolStripMenuItem.Checked;
        }

        private async void CheckForUpdatesNowToolStripMenuItem_Click(object sender, EventArgs e)
        {
            await lifecycleCoordinator.RunUpdateCheckAsync(
                ct => AutomaticUpdater.CheckForUpdatesNowAsync(this, ct, lifecycleCoordinator),
                isUiDisposed: () => IsDisposed || Disposing,
                onError: ex => MessageBox.Show($"Failed to check for updates: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
        }

        internal static string GetSelectedPropertyDescription(SelectedGridItemChangedEventArgs e) =>
            GetSelectedPropertyDescription(e?.NewSelection);

        internal static string GetSelectedPropertyDescription(GridItem selection) =>
            selection?.PropertyDescriptor?.Description ?? string.Empty;

        private void propertyGridAsset_SelectedGridItemChanged(object sender, SelectedGridItemChangedEventArgs e)
        {
            richTextBoxHelp.Text = GetSelectedPropertyDescription(e);
        }

        private void comboBoxGame_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (!programIsChangingStuff)
            {
                randomizer.game = comboBoxGame.SelectedIndex;
                randomizer.settings.ResetToDefault(randomizer.game);
                UpdateInterfaceFromRandomizer();
            }
        }

        private async void checkForUpdatesOnEditorFilesToolStripMenuItem_Click(object sender, EventArgs e)
        {
            await lifecycleCoordinator.RunUpdateCheckAsync(
                async ct =>
                {
                    var result = await AutomaticUpdater.CheckForUpdatesOnEditorFilesAsync(true, ct, owner: this);
                    if (IsDisposed || Disposing || lifecycleCoordinator.IsShutdownRequested)
                        return;

                    switch (result)
                    {
                        case UpdateStatus.AlreadyUpToDate:
                            MessageBox.Show(this, "Editor files are already up to date.", "Info", MessageBoxButtons.OK, MessageBoxIcon.Information);
                            break;
                        case UpdateStatus.Error:
                            MessageBox.Show(this, "Failed to download or update editor files.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                            break;
                    }
                },
                isUiDisposed: () => IsDisposed || Disposing,
                onError: ex => MessageBox.Show(this, $"Failed to download or update editor files: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
        }

        private void toolStripMenuItemHelp_Click(object sender, EventArgs e)
        {
            MessageBox.Show(Resources.HelpText, "Industrial Park Randomizer", MessageBoxButtons.OK);
        }

        private void propertyGridSettings_PropertyValueChanged(object s, PropertyValueChangedEventArgs e)
        {
            propertyGridSettings.Refresh();
        }
    }
}
