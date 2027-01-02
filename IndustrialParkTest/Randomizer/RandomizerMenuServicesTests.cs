using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Randomizer;
using IndustrialParkRandomizer.Helpers;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xunit;
using IndustrialPark.Other;
using IndustrialPark.MainWindow.Other;
using RandomizerEngine = IndustrialPark.Randomizer.Randomizer;

namespace IndustrialParkTest.Randomizer;

[Collection("Asset reference display")]
public sealed class RandomizerMenuServicesTests : IDisposable
{
    private readonly string tempRoot = Path.Combine(Path.GetTempPath(), $"ip_rand_menu_tests_{Guid.NewGuid():N}");

    public RandomizerMenuServicesTests()
    {
        Directory.CreateDirectory(tempRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(tempRoot))
            Directory.Delete(tempRoot, recursive: true);
    }

    #region RandomizerSettingsStore

    [Fact]
    public void LoadMenuSettings_ReturnsNotFoundWithDefaults_WhenFileDoesNotExist()
    {
        string path = Path.Combine(tempRoot, "missing_settings.json");

        RandomizerSettingsLoadResult result = RandomizerSettingsStore.LoadMenuSettings(path);

        Assert.Equal(RandomizerSettingsLoadStatus.NotFound, result.Status);
        Assert.True(result.IsFirstRun);
        Assert.False(result.Succeeded);
        Assert.NotNull(result.Settings);
        Assert.True(result.Settings.checkForUpdatesOnStartup);
        Assert.Null(result.Settings.heavyModManagerPath);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("null")]
    [InlineData("{not valid json")]
    public void LoadMenuSettings_FallsBackToDefaults_OnEmptyNullOrCorruptJson(string payload)
    {
        string path = Path.Combine(tempRoot, $"broken_{Guid.NewGuid():N}.json");
        File.WriteAllText(path, payload);

        RandomizerSettingsLoadResult result = RandomizerSettingsStore.LoadMenuSettings(path);

        Assert.Equal(RandomizerSettingsLoadStatus.Failed, result.Status);
        Assert.False(result.IsFirstRun);
        Assert.False(result.Succeeded);
        Assert.NotNull(result.Settings);
        Assert.True(result.Settings.checkForUpdatesOnStartup);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    [Fact]
    public void LoadAndSaveMenuSettings_RoundTripAndHandleIoErrorsGracefully()
    {
        string settingsPath = Path.Combine(tempRoot, "nested", "randomizer_settings.json");
        var input = new Randomizer_JSON_Settings
        {
            checkForUpdatesOnStartup = false,
            heavyModManagerPath = Path.Combine(tempRoot, "HMM", "HeavyModManager.exe")
        };

        RandomizerIoResult saveResult = RandomizerSettingsStore.SaveMenuSettings(settingsPath, input);
        Assert.True(saveResult.Succeeded);

        RandomizerSettingsLoadResult loadResult = RandomizerSettingsStore.LoadMenuSettings(settingsPath);
        Assert.True(loadResult.Succeeded);
        Assert.Equal(RandomizerSettingsLoadStatus.Loaded, loadResult.Status);
        Assert.False(loadResult.Settings.checkForUpdatesOnStartup);
        Assert.Equal(input.heavyModManagerPath, loadResult.Settings.heavyModManagerPath);

        // Targeting an existing directory as a file path fails cleanly on all platforms without throwing.
        string dirAsFile = Path.Combine(tempRoot, "dir_as_file");
        Directory.CreateDirectory(dirAsFile);

        RandomizerIoResult failedSave = RandomizerSettingsStore.SaveMenuSettings(dirAsFile, input);
        Assert.False(failedSave.Succeeded);
        Assert.False(string.IsNullOrWhiteSpace(failedSave.ErrorMessage));

        RandomizerSettingsLoadResult failedLoad = RandomizerSettingsStore.LoadMenuSettings(dirAsFile);
        Assert.Equal(RandomizerSettingsLoadStatus.Failed, failedLoad.Status);
        Assert.NotNull(failedLoad.Settings);
        Assert.False(string.IsNullOrWhiteSpace(failedLoad.ErrorMessage));
    }

    [Fact]
    public void PresetSaveAndLoad_RoundTripsValidPreset_AndRejectsInvalidOrMismatchedPayloads()
    {
        string presetPath = Path.Combine(tempRoot, "preset.json");
        var original = new RandomizerEngine(1);
        original.SetSeed("scooby-seed");
        original.settings.Music = false;

        RandomizerIoResult saveResult = RandomizerSettingsStore.SavePreset(presetPath, original);
        Assert.True(saveResult.Succeeded);

        RandomizerPresetLoadResult loaded = RandomizerSettingsStore.LoadPreset(presetPath);
        Assert.True(loaded.Succeeded);
        Assert.Equal(RandomizerPresetLoadStatus.Loaded, loaded.Status);
        Assert.NotNull(loaded.Preset);
        Assert.NotNull(loaded.Preset.settings);
        Assert.Equal(1, loaded.Preset.game);
        Assert.Equal("scooby-seed", loaded.Preset.seedText);
        Assert.False(loaded.Preset.settings.Music);

        // Wrong version
        string wrongVersionPath = Path.Combine(tempRoot, "wrong_version.json");
        File.WriteAllText(wrongVersionPath, JsonConvert.SerializeObject(new
        {
            version = RandomizerEngine.currVersion - 1,
            game = 0,
            seedText = "abc",
            seed = 123u,
            settings = new RandomizerSettings()
        }));
        RandomizerPresetLoadResult wrongVersion = RandomizerSettingsStore.LoadPreset(wrongVersionPath);
        Assert.False(wrongVersion.Succeeded);
        Assert.Equal(RandomizerPresetLoadStatus.VersionMismatch, wrongVersion.Status);
        Assert.Null(wrongVersion.Preset);

        // Missing settings with matching version
        string nullSettingsPath = Path.Combine(tempRoot, "null_settings.json");
        File.WriteAllText(nullSettingsPath, JsonConvert.SerializeObject(new
        {
            version = RandomizerEngine.currVersion,
            game = 0,
            seedText = "abc",
            seed = 123u,
            settings = (RandomizerSettings)null
        }));
        RandomizerPresetLoadResult nullSettings = RandomizerSettingsStore.LoadPreset(nullSettingsPath);
        Assert.False(nullSettings.Succeeded);
        Assert.Equal(RandomizerPresetLoadStatus.InvalidPayload, nullSettings.Status);
        Assert.Null(nullSettings.Preset);

        // Null / empty / corrupt payloads
        foreach (string badPayload in new[] { "", "null", "{bad json" })
        {
            string badPath = Path.Combine(tempRoot, $"bad_{Guid.NewGuid():N}.json");
            File.WriteAllText(badPath, badPayload);
            RandomizerPresetLoadResult badResult = RandomizerSettingsStore.LoadPreset(badPath);
            Assert.False(badResult.Succeeded);
            Assert.Null(badResult.Preset);
            Assert.False(string.IsNullOrWhiteSpace(badResult.ErrorMessage));
        }

        // Unwritable save path (directory)
        string dirPath = Path.Combine(tempRoot, "preset_dir");
        Directory.CreateDirectory(dirPath);
        RandomizerIoResult failedSave = RandomizerSettingsStore.SavePreset(dirPath, original);
        Assert.False(failedSave.Succeeded);
        Assert.False(string.IsNullOrWhiteSpace(failedSave.ErrorMessage));
    }

    #endregion

    #region RandomizerLaunchPlanner

    [Theory]
    [InlineData(-1)]
    [InlineData(3)]
    [InlineData(99)]
    public void CreatePlan_RejectsInvalidGameIndex_WithoutThrowing(int invalidGame)
    {
        var randomizer = new RandomizerEngine(0) { game = invalidGame };

        RandomizerLaunchPlanResult result = RandomizerLaunchPlanner.CreatePlan(
            randomizer,
            isHmm: false,
            heavyModManagerPath: null,
            mainDolPath: Path.Combine(tempRoot, "game", "sys", "main.dol"));

        Assert.False(result.Succeeded);
        Assert.Null(result.Plan);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("main.dol")]
    [InlineData(@"C:\main.dol")]
    [InlineData("/main.dol")]
    public void CreatePlan_RejectsRootOrParentlessMainDolPaths_WithoutThrowing(string invalidMainDolPath)
    {
        var randomizer = new RandomizerEngine(0);

        RandomizerLaunchPlanResult result = RandomizerLaunchPlanner.CreatePlan(
            randomizer,
            isHmm: false,
            heavyModManagerPath: null,
            mainDolPath: invalidMainDolPath);

        Assert.False(result.Succeeded);
        Assert.Null(result.Plan);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    [Fact]
    public void CreatePlan_AssemblesHmmPlanWithModMetadataAndCodes()
    {
        string hmmDir = Path.Combine(tempRoot, "HMM");
        string hmmExe = Path.Combine(hmmDir, "HeavyModManager.exe");
        string expectedBackup = Path.Combine(hmmDir, "Games", "gc", "bfbb", "backup", "files");
        Directory.CreateDirectory(expectedBackup);

        var randomizer = new RandomizerEngine(0);
        randomizer.SetSeed("12345");
        randomizer.settings.skipSpatulaAnims = true;
        randomizer.settings.widescreen = true;

        var timestamp = new DateTime(2026, 12, 18, 10, 20, 30);
        RandomizerLaunchPlanResult result = RandomizerLaunchPlanner.CreatePlan(
            randomizer,
            isHmm: true,
            heavyModManagerPath: hmmExe,
            mainDolPath: null,
            now: timestamp);

        Assert.True(result.Succeeded);
        Assert.NotNull(result.Plan);
        Assert.True(result.Plan.IsHmm);
        Assert.Equal("bfbb", result.Plan.GameFolderName);
        Assert.Equal("sb.ini", result.Plan.GameIniName);
        Assert.Equal(expectedBackup, result.Plan.BackupDir);
        Assert.NotNull(result.Plan.Mod);
        Assert.Equal(HMM_Game.BFBB, result.Plan.Mod.Game);
        Assert.Equal("Randomized Game 2026-12-18 10:20:30 [12345]", result.Plan.Mod.ModName);
        Assert.Contains("$skip spatula anims", result.Plan.Mod.ArCodes);
        Assert.Contains("$16x9 aspect", result.Plan.Mod.GeckoCodes);
        Assert.Equal("bfbb-randomizer-12345-2855923625", result.Plan.Mod.ModId);
        Assert.Equal($"bfbb-randomizer-{randomizer.seed}-{randomizer.settings.ComputeDeterministicHash()}", result.Plan.Mod.ModId);
        Assert.Equal(Path.Combine(hmmDir, "Mods", result.Plan.Mod.ModId), result.Plan.ModDir);
        Assert.Equal(Path.Combine(result.Plan.ModDir, "files"), result.Plan.DestinationDir);
        Assert.Empty(result.Plan.UnsupportedCodes);
    }

    [Fact]
    public void CreatePlan_ProducesDeterministicModIdForEqualSettings_AndChangesWhenSettingsDiffer()
    {
        string hmmDir = Path.Combine(tempRoot, "HMM_Deterministic");
        string hmmExe = Path.Combine(hmmDir, "HeavyModManager.exe");
        string expectedBackup = Path.Combine(hmmDir, "Games", "gc", "scooby", "backup", "files");
        Directory.CreateDirectory(expectedBackup);

        var first = new RandomizerEngine(1);
        first.SetSeed("98765");
        first.settings.skipFiles = ["s006"];
        first.settings.skipFilesWarps = ["s005", "s006"];

        var second = new RandomizerEngine(1);
        second.SetSeed("98765");
        second.settings.skipFiles = ["s006"];
        second.settings.skipFilesWarps = ["s005", "s006"];

        var timestamp = new DateTime(2026, 12, 18, 10, 20, 30);
        RandomizerLaunchPlanResult plan1 = RandomizerLaunchPlanner.CreatePlan(first, isHmm: true, hmmExe, mainDolPath: null, now: timestamp);
        RandomizerLaunchPlanResult plan2 = RandomizerLaunchPlanner.CreatePlan(second, isHmm: true, hmmExe, mainDolPath: null, now: timestamp);

        Assert.True(plan1.Succeeded);
        Assert.True(plan2.Succeeded);
        Assert.Equal(plan1.Plan.Mod.ModId, plan2.Plan.Mod.ModId);
        Assert.Equal(plan1.Plan.ModDir, plan2.Plan.ModDir);

        second.settings.Food = !second.settings.Food;
        RandomizerLaunchPlanResult planChangedFood = RandomizerLaunchPlanner.CreatePlan(second, isHmm: true, hmmExe, mainDolPath: null, now: timestamp);
        Assert.True(planChangedFood.Succeeded);
        Assert.NotEqual(plan1.Plan.Mod.ModId, planChangedFood.Plan.Mod.ModId);

        second.settings.Food = first.settings.Food;
        second.settings.Power_Up_Pool_Scooby.Shovel = 9;
        RandomizerLaunchPlanResult planChangedPool = RandomizerLaunchPlanner.CreatePlan(second, isHmm: true, hmmExe, mainDolPath: null, now: timestamp);
        Assert.True(planChangedPool.Succeeded);
        Assert.NotEqual(plan1.Plan.Mod.ModId, planChangedPool.Plan.Mod.ModId);
    }

    [Fact]
    public void CreatePlan_RejectsMissingHmmBackupAndInvalidHmmPath()
    {
        var randomizer = new RandomizerEngine(2);

        RandomizerLaunchPlanResult missingBackup = RandomizerLaunchPlanner.CreatePlan(
            randomizer,
            isHmm: true,
            heavyModManagerPath: Path.Combine(tempRoot, "EmptyHMM", "HeavyModManager.exe"),
            mainDolPath: null);

        Assert.False(missingBackup.Succeeded);
        Assert.Contains("backup", missingBackup.ErrorMessage, StringComparison.OrdinalIgnoreCase);

        RandomizerLaunchPlanResult bareFile = RandomizerLaunchPlanner.CreatePlan(
            randomizer,
            isHmm: true,
            heavyModManagerPath: "HeavyModManager.exe",
            mainDolPath: null);

        Assert.False(bareFile.Succeeded);
        Assert.False(string.IsNullOrWhiteSpace(bareFile.ErrorMessage));
    }

    [Fact]
    public void CreatePlan_AssemblesExtractedFilesPlanAndListsUnsupportedCodes()
    {
        string gameRoot = Path.Combine(tempRoot, "extracted_game");
        string mainDol = Path.Combine(gameRoot, "sys", "main.dol");

        var randomizer = new RandomizerEngine(0);
        randomizer.settings.skipSpatulaAnims = true;
        randomizer.settings.widescreen = true;

        RandomizerLaunchPlanResult result = RandomizerLaunchPlanner.CreatePlan(
            randomizer,
            isHmm: false,
            heavyModManagerPath: null,
            mainDolPath: mainDol);

        Assert.True(result.Succeeded);
        Assert.NotNull(result.Plan);
        Assert.False(result.Plan.IsHmm);
        Assert.Null(result.Plan.Mod);
        Assert.Null(result.Plan.ModDir);
        Assert.Equal(Path.Combine(gameRoot, "files"), result.Plan.BackupDir);
        Assert.Equal(Path.Combine(gameRoot, "files"), result.Plan.DestinationDir);
        Assert.Equal(
            ["Skip Spatula Animations AR Code", "Widescreen Gecko Code"],
            result.Plan.UnsupportedCodes);
    }

    #endregion

    #region PropertyGrid selection description fallback

    private sealed class StubGridItem(PropertyDescriptor descriptor) : GridItem
    {
        public override GridItemCollection GridItems => GridItemCollection.Empty;
        public override GridItemType GridItemType => GridItemType.Property;
        public override string Label => descriptor?.Name ?? string.Empty;
        public override GridItem Parent => null;
        public override PropertyDescriptor PropertyDescriptor => descriptor;
        public override object Value => null;
        public override bool Select() => false;
    }

    private sealed class SampleDescribedObject
    {
        [Description("Randomize pickup locations.")]
        public bool DescribedProp { get; set; }

        public bool UndescribedProp { get; set; }
    }

    [Fact]
    public void GetSelectedPropertyDescription_SafelyHandlesNullArgsNullSelectionAndNullDescriptor()
    {
        Assert.Equal(string.Empty, RandomizerMenu.GetSelectedPropertyDescription((SelectedGridItemChangedEventArgs)null));
        Assert.Equal(string.Empty, RandomizerMenu.GetSelectedPropertyDescription(new SelectedGridItemChangedEventArgs(null, null)));
        Assert.Equal(string.Empty, RandomizerMenu.GetSelectedPropertyDescription(new SelectedGridItemChangedEventArgs(null, new StubGridItem(null))));

        PropertyDescriptorCollection props = TypeDescriptor.GetProperties(typeof(SampleDescribedObject));
        var describedItem = new StubGridItem(props[nameof(SampleDescribedObject.DescribedProp)]);
        var undescribedItem = new StubGridItem(props[nameof(SampleDescribedObject.UndescribedProp)]);

        Assert.Equal(
            "Randomize pickup locations.",
            RandomizerMenu.GetSelectedPropertyDescription(new SelectedGridItemChangedEventArgs(null, describedItem)));
        Assert.Equal(
            string.Empty,
            RandomizerMenu.GetSelectedPropertyDescription(new SelectedGridItemChangedEventArgs(null, undescribedItem)));
    }

    #endregion

    #region UI preflight in RandomizerRunCoordinator and WinFormsRandomizerHost

    [Fact]
    public async Task RunAsync_DisablesUiBeforePreflightAndCreatingProgress_AndDeclinedShortCircuits()
    {
        using var lifecycle = new MainFormAsyncLifecycleCoordinator();
        var coordinator = new RandomizerRunCoordinator(lifecycle);

        var events = new List<string>();
        int workerCalls = 0;
        int writeCalls = 0;
        RandomizerRunResult completedResult = null;

        RandomizerRunResult declinedResult = await coordinator.RunAsync(
            executeRandomizer: (_, _) =>
            {
                workerCalls++;
                return RandomizerRunResult.Success("ok", "BOOT=HB02", "");
            },
            writeOutputs: _ => writeCalls++,
            createProgress: () =>
            {
                events.Add("createProgress");
                return NullProgressBar.Instance;
            },
            closeProgress: _ => events.Add("closeProgress"),
            setUiEnabled: enabled => events.Add($"setUiEnabled:{enabled}"),
            onCompleted: r => completedResult = r,
            preflightAsync: async ct =>
            {
                await Task.Yield();
                events.Add("preflight");
                Assert.True(coordinator.IsRunning);
                return RandomizerRunCoordinator.MapEditorFilesPreflightStatus(UpdateStatus.UserDeclined);
            });

        Assert.Equal(RandomizerRunStatus.Canceled, declinedResult.Status);
        Assert.Equal(["setUiEnabled:False", "preflight", "setUiEnabled:True"], events);
        Assert.Equal(0, workerCalls);
        Assert.Equal(0, writeCalls);
        Assert.Same(declinedResult, completedResult);
        Assert.False(coordinator.IsRunning);

        // Now verify ordering when preflight succeeds (returns null).
        events.Clear();
        completedResult = null;
        RandomizerRunResult okResult = await coordinator.RunAsync(
            executeRandomizer: (_, _) =>
            {
                events.Add("worker");
                return RandomizerRunResult.Success("done", "BOOT=HB02", "");
            },
            createProgress: () =>
            {
                events.Add("createProgress");
                return NullProgressBar.Instance;
            },
            closeProgress: _ => events.Add("closeProgress"),
            setUiEnabled: enabled => events.Add($"setUiEnabled:{enabled}"),
            onCompleted: r => completedResult = r,
            preflightAsync: async ct =>
            {
                await Task.Yield();
                events.Add("preflight");
                return RandomizerRunCoordinator.MapEditorFilesPreflightStatus(UpdateStatus.AlreadyUpToDate);
            });

        Assert.Equal(RandomizerRunStatus.Succeeded, okResult.Status);
        Assert.Equal(
            ["setUiEnabled:False", "preflight", "createProgress", "worker", "closeProgress", "setUiEnabled:True"],
            events);
        Assert.Same(okResult, completedResult);
    }

    [Fact]
    public async Task RunAsync_PreflightErrorRestoresUi_AndShutdownCancellationSkipsReEnableAndWorker()
    {
        using var lifecycle = new MainFormAsyncLifecycleCoordinator();
        var coordinator = new RandomizerRunCoordinator(lifecycle);

        var errorUiTransitions = new List<bool>();
        int workerCalls = 0;

        RandomizerRunResult errorResult = await coordinator.RunAsync(
            executeRandomizer: (_, _) =>
            {
                workerCalls++;
                return RandomizerRunResult.Success("ok", "BOOT=HB02", "");
            },
            setUiEnabled: enabled => errorUiTransitions.Add(enabled),
            preflightAsync: _ => Task.FromResult(RandomizerRunCoordinator.MapEditorFilesPreflightStatus(UpdateStatus.Error)));

        Assert.Equal(RandomizerRunStatus.Failed, errorResult.Status);
        Assert.Equal([false, true], errorUiTransitions);
        Assert.Equal(0, workerCalls);

        // Shutdown cancellation during preflight returns Disposed and skips UI re-enable and onCompleted.
        var shutdownUiTransitions = new List<bool>();
        int completedCalls = 0;
        RandomizerRunResult disposedResult = await coordinator.RunAsync(
            executeRandomizer: (_, _) =>
            {
                workerCalls++;
                return RandomizerRunResult.Success("ok", "BOOT=HB02", "");
            },
            setUiEnabled: enabled => shutdownUiTransitions.Add(enabled),
            onCompleted: _ => completedCalls++,
            preflightAsync: ct =>
            {
                lifecycle.CancelShutdown();
                ct.ThrowIfCancellationRequested();
                return Task.FromResult<RandomizerRunResult>(null);
            });

        Assert.Equal(RandomizerRunStatus.Disposed, disposedResult.Status);
        Assert.Equal([false], shutdownUiTransitions);
        Assert.Equal(0, workerCalls);
        Assert.Equal(0, completedCalls);
    }

    [Fact]
    public void WinFormsRandomizerHost_UsesPreflightEditorFilesStatus_WithoutInvokingWorkerUpdateCheck()
    {
        using var cts = new CancellationTokenSource();
        int fallbackUpdateCalls = 0;

        var host = new WinFormsRandomizerHost(
            archiveHost: HeadlessArchiveHost.Instance,
            editorFilesFolder: tempRoot,
            owner: null,
            cancellationToken: cts.Token,
            resolveUnknownPlatformDialog: () => Platform.GameCube,
            showDiagnosticMessage: _ => { },
            marshalPlatform: (_, fn, _) => fn(),
            marshalAction: (_, act, _) => { act(); return true; },
            preflightEditorFilesUpdateStatus: UpdateStatus.AlreadyUpToDate,
            checkForUpdatesOnEditorFiles: () =>
            {
                fallbackUpdateCalls++;
                return UpdateStatus.Error;
            });

        Assert.Equal(UpdateStatus.AlreadyUpToDate, host.CheckForUpdatesOnEditorFiles());
        Assert.Equal(0, fallbackUpdateCalls);

        // PerformWithResult with preflight UserDeclined cancels cleanly without calling fallback updater.
        var declinedHost = new WinFormsRandomizerHost(
            archiveHost: HeadlessArchiveHost.Instance,
            editorFilesFolder: tempRoot,
            owner: null,
            cancellationToken: cts.Token,
            resolveUnknownPlatformDialog: () => Platform.GameCube,
            showDiagnosticMessage: _ => { },
            marshalPlatform: (_, fn, _) => fn(),
            marshalAction: (_, act, _) => { act(); return true; },
            preflightEditorFilesUpdateStatus: UpdateStatus.UserDeclined,
            checkForUpdatesOnEditorFiles: () =>
            {
                fallbackUpdateCalls++;
                return UpdateStatus.AlreadyUpToDate;
            });

        var randomizer = new RandomizerEngine(0);
        RandomizerRunResult runResult = randomizer.PerformWithResult(tempRoot, tempRoot, NullProgressBar.Instance, declinedHost, cts.Token);
        Assert.Equal(RandomizerRunStatus.Canceled, runResult.Status);
        Assert.Equal(0, fallbackUpdateCalls);

        // Cancellation still overrides cached preflight status.
        cts.Cancel();
        Assert.Equal(UpdateStatus.UserDeclined, host.CheckForUpdatesOnEditorFiles());
        Assert.Equal(0, fallbackUpdateCalls);
    }

    #endregion

    #region AutomaticUpdater owner-aware prompt callbacks

    [Fact]
    public async Task CheckForUpdatesOnEditorFilesCoreAsync_UsesInjectedPromptCallbacks_AndRespectsDeclineAndCancellation()
    {
        var ct = TestContext.Current.CancellationToken;
        var promptsSeen = new List<(string Message, string Title)>();
        int downloadCalls = 0;

        var declinePrompts = new UpdatePromptCallbacks
        {
            Confirm = (msg, title) =>
            {
                promptsSeen.Add((msg, title));
                return false;
            }
        };

        UpdateStatus declinedMissing = await AutomaticUpdater.CheckForUpdatesOnEditorFilesCoreAsync(
            downloadWhenNotFound: true,
            verifyEditorFilesAsync: _ => Task.FromResult(UpdateStatus.DoesNotExist),
            downloadEditorFilesAsync: _ => { downloadCalls++; return Task.FromResult(true); },
            prompts: declinePrompts,
            cancellationToken: ct);

        Assert.Equal(UpdateStatus.UserDeclined, declinedMissing);
        Assert.Equal(0, downloadCalls);
        Assert.Single(promptsSeen);
        Assert.Equal("Editor Files Not Found", promptsSeen[0].Title);

        // When downloadWhenNotFound is false, DoesNotExist returns directly without prompting.
        promptsSeen.Clear();
        UpdateStatus noDownload = await AutomaticUpdater.CheckForUpdatesOnEditorFilesCoreAsync(
            downloadWhenNotFound: false,
            verifyEditorFilesAsync: _ => Task.FromResult(UpdateStatus.DoesNotExist),
            downloadEditorFilesAsync: _ => { downloadCalls++; return Task.FromResult(true); },
            prompts: declinePrompts,
            cancellationToken: ct);

        Assert.Equal(UpdateStatus.DoesNotExist, noDownload);
        Assert.Empty(promptsSeen);

        // Accepting an available update triggers download.
        var acceptPrompts = new UpdatePromptCallbacks
        {
            Confirm = (msg, title) =>
            {
                promptsSeen.Add((msg, title));
                return true;
            }
        };

        UpdateStatus downloaded = await AutomaticUpdater.CheckForUpdatesOnEditorFilesCoreAsync(
            downloadWhenNotFound: true,
            verifyEditorFilesAsync: _ => Task.FromResult(UpdateStatus.Available),
            downloadEditorFilesAsync: _ => { downloadCalls++; return Task.FromResult(true); },
            prompts: acceptPrompts,
            cancellationToken: ct);

        Assert.Equal(UpdateStatus.Downloaded, downloaded);
        Assert.Equal(1, downloadCalls);
        Assert.Single(promptsSeen);
        Assert.Equal("Update Found", promptsSeen[0].Title);
    }

    #endregion

    #region RandomizerMenuStatePresenter

    [Theory]
    [InlineData(0, 3, 0)]
    [InlineData(2, 3, 2)]
    [InlineData(-1, 3, null)]
    [InlineData(3, 3, null)]
    [InlineData(0, 0, null)]
    public void StatePresenter_ClampGameIndex_ReturnsIndexOnlyWhenInRange(int gameIndex, int gameCount, int? expected)
    {
        Assert.Equal(expected, RandomizerMenuStatePresenter.ClampGameIndex(gameIndex, gameCount));
    }

    [Fact]
    public void StatePresenter_BuildViewState_FormatsPathsEnableRulesAndSeed()
    {
        string hmmExe = Path.Combine(tempRoot, "HMM", "HeavyModManager.exe");
        string mainDol = Path.Combine(tempRoot, "Extracted", "sys", "main.dol");

        RandomizerMenuViewState hmmMissing = RandomizerMenuStatePresenter.BuildViewState(
            gameIndex: 0,
            gameCount: 3,
            isHmmMode: true,
            heavyModManagerPath: hmmExe,
            mainDolPath: mainDol,
            seedText: "abc",
            seed: 42u,
            fileExists: _ => false);

        Assert.Equal(0, hmmMissing.SelectedGameIndex);
        Assert.Equal("Heavy Mod Manager path not set", hmmMissing.PathStatusText);
        Assert.False(hmmMissing.CanRun);
        Assert.Equal("abc", hmmMissing.SeedText);
        Assert.Equal("Seed: 42", hmmMissing.SeedLabelText);

        RandomizerMenuViewState hmmPresent = RandomizerMenuStatePresenter.BuildViewState(
            gameIndex: 1,
            gameCount: 3,
            isHmmMode: true,
            heavyModManagerPath: hmmExe,
            mainDolPath: null,
            seedText: null,
            seed: 99u,
            fileExists: p => p == hmmExe);

        Assert.Equal(1, hmmPresent.SelectedGameIndex);
        Assert.Equal("Heavy Mod Manager path: " + Path.GetDirectoryName(hmmExe), hmmPresent.PathStatusText);
        Assert.True(hmmPresent.CanRun);
        Assert.Equal(string.Empty, hmmPresent.SeedText);
        Assert.Equal("Seed: 99", hmmPresent.SeedLabelText);

        RandomizerMenuViewState filesMissing = RandomizerMenuStatePresenter.BuildViewState(
            gameIndex: 5,
            gameCount: 3,
            isHmmMode: false,
            heavyModManagerPath: hmmExe,
            mainDolPath: mainDol,
            seedText: "seed",
            seed: 7u,
            fileExists: p => p == hmmExe);

        Assert.Null(filesMissing.SelectedGameIndex);
        Assert.Equal("sys folder path not set", filesMissing.PathStatusText);
        Assert.False(filesMissing.CanRun);

        RandomizerMenuViewState filesPresent = RandomizerMenuStatePresenter.BuildViewState(
            gameIndex: 2,
            gameCount: 3,
            isHmmMode: false,
            heavyModManagerPath: null,
            mainDolPath: mainDol,
            seedText: "seed",
            seed: 7u,
            fileExists: p => p == mainDol);

        Assert.Equal(2, filesPresent.SelectedGameIndex);
        Assert.Equal("sys folder path: " + Path.GetDirectoryName(mainDol), filesPresent.PathStatusText);
        Assert.True(filesPresent.CanRun);
    }

    [Fact]
    public void StatePresenter_ClassifyStartupNotice_MapsFirstRunWarningAndLoaded()
    {
        Assert.Equal(RandomizerStartupNoticeKind.None, RandomizerMenuStatePresenter.ClassifyStartupNotice(null).Kind);

        var loaded = new RandomizerSettingsLoadResult(RandomizerSettingsLoadStatus.Loaded, new Randomizer_JSON_Settings());
        RandomizerStartupNotice loadedNotice = RandomizerMenuStatePresenter.ClassifyStartupNotice(loaded);
        Assert.Equal(RandomizerStartupNoticeKind.None, loadedNotice.Kind);
        Assert.False(loadedNotice.ShouldSaveDefaultSettings);

        var firstRun = new RandomizerSettingsLoadResult(RandomizerSettingsLoadStatus.NotFound, new Randomizer_JSON_Settings());
        RandomizerStartupNotice firstRunNotice = RandomizerMenuStatePresenter.ClassifyStartupNotice(firstRun);
        Assert.Equal(RandomizerStartupNoticeKind.FirstRun, firstRunNotice.Kind);
        Assert.True(firstRunNotice.ShouldSaveDefaultSettings);
        Assert.Contains("Heavy Iron Modding Wiki", firstRunNotice.Message);

        var failed = new RandomizerSettingsLoadResult(RandomizerSettingsLoadStatus.Failed, new Randomizer_JSON_Settings(), "Corrupt JSON");
        RandomizerStartupNotice warningNotice = RandomizerMenuStatePresenter.ClassifyStartupNotice(failed);
        Assert.Equal(RandomizerStartupNoticeKind.SettingsWarning, warningNotice.Kind);
        Assert.Equal("Settings Warning", warningNotice.Title);
        Assert.Equal("Corrupt JSON", warningNotice.Message);
        Assert.False(warningNotice.ShouldSaveDefaultSettings);

        var failedBlank = new RandomizerSettingsLoadResult(RandomizerSettingsLoadStatus.Failed, new Randomizer_JSON_Settings(), "   ");
        RandomizerStartupNotice fallbackWarning = RandomizerMenuStatePresenter.ClassifyStartupNotice(failedBlank);
        Assert.Equal(RandomizerStartupNoticeKind.SettingsWarning, fallbackWarning.Kind);
        Assert.False(string.IsNullOrWhiteSpace(fallbackWarning.Message));
    }

    [Fact]
    public void StatePresenter_CreateRunResultDialogAndEditorFilesDialog_MapAllStatuses()
    {
        Assert.Null(RandomizerMenuStatePresenter.CreateRunResultDialog(null));
        Assert.Null(RandomizerMenuStatePresenter.CreateRunResultDialog(RandomizerRunResult.Disposed()));
        Assert.Null(RandomizerMenuStatePresenter.CreateRunResultDialog(RandomizerRunResult.RejectedBusy()));

        RandomizerDialogMessage success = RandomizerMenuStatePresenter.CreateRunResultDialog(
            RandomizerRunResult.Success("Done!", "BOOT=HB01", ""));
        Assert.Equal("Randomization Complete", success.Title);
        Assert.Equal("Done!", success.Message);
        Assert.Equal(RandomizerNoticeKind.Information, success.Kind);

        RandomizerDialogMessage canceledDefault = RandomizerMenuStatePresenter.CreateRunResultDialog(
            new RandomizerRunResult(RandomizerRunStatus.Canceled, ""));
        Assert.Equal("Randomization Canceled", canceledDefault.Title);
        Assert.Equal("Randomization was canceled.", canceledDefault.Message);
        Assert.Equal(RandomizerNoticeKind.Information, canceledDefault.Kind);

        RandomizerDialogMessage failed = RandomizerMenuStatePresenter.CreateRunResultDialog(
            RandomizerRunResult.Failed("Disk full"));
        Assert.Equal("Randomization Error", failed.Title);
        Assert.Equal("Disk full", failed.Message);
        Assert.Equal(RandomizerNoticeKind.Error, failed.Kind);

        RandomizerDialogMessage failedDefault = RandomizerMenuStatePresenter.CreateRunResultDialog(
            RandomizerRunResult.Failed(""));
        Assert.Equal("Randomization failed.", failedDefault.Message);
        Assert.Equal(RandomizerNoticeKind.Error, failedDefault.Kind);

        RandomizerDialogMessage upToDate = RandomizerMenuStatePresenter.CreateEditorFilesUpdateDialog(UpdateStatus.AlreadyUpToDate);
        Assert.Equal(RandomizerNoticeKind.Information, upToDate.Kind);
        Assert.Equal("Info", upToDate.Title);

        RandomizerDialogMessage editorError = RandomizerMenuStatePresenter.CreateEditorFilesUpdateDialog(UpdateStatus.Error);
        Assert.Equal(RandomizerNoticeKind.Error, editorError.Kind);
        Assert.Equal("Error", editorError.Title);

        Assert.Null(RandomizerMenuStatePresenter.CreateEditorFilesUpdateDialog(UpdateStatus.Downloaded));
        Assert.Null(RandomizerMenuStatePresenter.CreateEditorFilesUpdateDialog(UpdateStatus.UserDeclined));
    }

    #endregion

    #region RandomizerUpdateCoordinator

    [Fact]
    public async Task UpdateCoordinator_StartupCheck_HandlesDownloadShutdownErrorAndCancellation()
    {
        using var lifecycle = new MainFormAsyncLifecycleCoordinator();
        var coordinator = new RandomizerUpdateCoordinator(lifecycle);

        int closeCalls = 0;
        int discardCalls = 0;
        Exception caughtError = null;

        WorkspaceActionStatus downloadedStatus = await coordinator.CheckForUpdatesOnStartupAsync(
            checkForUpdatesAsync: _ => Task.FromResult(UpdateStatus.Downloaded),
            discardPendingRelease: () => discardCalls++,
            closeForUpdate: () => closeCalls++,
            onError: ex => caughtError = ex);

        Assert.Equal(WorkspaceActionStatus.Completed, downloadedStatus);
        Assert.Equal(1, closeCalls);
        Assert.Equal(0, discardCalls);
        Assert.Null(caughtError);

        // Exception path surfaces to onError and returns Failed.
        WorkspaceActionStatus failedStatus = await coordinator.CheckForUpdatesOnStartupAsync(
            checkForUpdatesAsync: _ => Task.FromException<UpdateStatus>(new InvalidOperationException("network down")),
            discardPendingRelease: () => discardCalls++,
            closeForUpdate: () => closeCalls++,
            onError: ex => caughtError = ex);

        Assert.Equal(WorkspaceActionStatus.Failed, failedStatus);
        Assert.IsType<InvalidOperationException>(caughtError);
        Assert.Equal("network down", caughtError.Message);

        // Cancellation path returns Canceled without calling onError.
        caughtError = null;
        WorkspaceActionStatus canceledStatus = await coordinator.CheckForUpdatesOnStartupAsync(
            checkForUpdatesAsync: _ => Task.FromException<UpdateStatus>(new OperationCanceledException()),
            discardPendingRelease: () => discardCalls++,
            closeForUpdate: () => closeCalls++,
            onError: ex => caughtError = ex);

        Assert.Equal(WorkspaceActionStatus.Canceled, canceledStatus);
        Assert.Null(caughtError);

        // Shutdown during download discards pending release instead of closing for update.
        bool uiDisposed = false;
        WorkspaceActionStatus shutdownDownloadStatus = await coordinator.CheckForUpdatesOnStartupAsync(
            checkForUpdatesAsync: _ =>
            {
                uiDisposed = true;
                return Task.FromResult(UpdateStatus.Downloaded);
            },
            discardPendingRelease: () => discardCalls++,
            closeForUpdate: () => closeCalls++,
            isUiDisposed: () => uiDisposed,
            onError: ex => caughtError = ex);

        Assert.Equal(WorkspaceActionStatus.Completed, shutdownDownloadStatus);
        Assert.Equal(1, closeCalls);
        Assert.Equal(1, discardCalls);
    }

    [Fact]
    public async Task UpdateCoordinator_ManualAndEditorFilesChecks_ReportDialogsErrorsAndSuppressOnCancelOrDispose()
    {
        using var lifecycle = new MainFormAsyncLifecycleCoordinator();
        var coordinator = new RandomizerUpdateCoordinator(lifecycle);
        var dialogs = new List<RandomizerDialogMessage>();

        WorkspaceActionStatus nowError = await coordinator.CheckForUpdatesNowAsync(
            checkForUpdatesNowAsync: _ => Task.FromException(new IOException("timeout")),
            showDialog: dialogs.Add);

        Assert.Equal(WorkspaceActionStatus.Failed, nowError);
        RandomizerDialogMessage nowDialog = Assert.Single(dialogs);
        Assert.Equal(RandomizerNoticeKind.Error, nowDialog.Kind);
        Assert.Contains("timeout", nowDialog.Message);

        dialogs.Clear();
        WorkspaceActionStatus nowCanceled = await coordinator.CheckForUpdatesNowAsync(
            checkForUpdatesNowAsync: _ => Task.FromException(new OperationCanceledException()),
            showDialog: dialogs.Add);
        Assert.Equal(WorkspaceActionStatus.Canceled, nowCanceled);
        Assert.Empty(dialogs);

        WorkspaceActionStatus upToDate = await coordinator.CheckForUpdatesOnEditorFilesAsync(
            checkForUpdatesOnEditorFilesAsync: _ => Task.FromResult(UpdateStatus.AlreadyUpToDate),
            showDialog: dialogs.Add);
        Assert.Equal(WorkspaceActionStatus.Completed, upToDate);
        RandomizerDialogMessage upToDateDialog = Assert.Single(dialogs);
        Assert.Equal(RandomizerNoticeKind.Information, upToDateDialog.Kind);

        dialogs.Clear();
        WorkspaceActionStatus editorError = await coordinator.CheckForUpdatesOnEditorFilesAsync(
            checkForUpdatesOnEditorFilesAsync: _ => Task.FromException<UpdateStatus>(new InvalidOperationException("bad zip")),
            showDialog: dialogs.Add);
        Assert.Equal(WorkspaceActionStatus.Failed, editorError);
        RandomizerDialogMessage editorErrorDialog = Assert.Single(dialogs);
        Assert.Equal(RandomizerNoticeKind.Error, editorErrorDialog.Kind);
        Assert.Contains("bad zip", editorErrorDialog.Message);

        // Shutting down suppresses dialog on error and rejects subsequent checks.
        dialogs.Clear();
        lifecycle.CancelShutdown();
        WorkspaceActionStatus rejected = await coordinator.CheckForUpdatesOnEditorFilesAsync(
            checkForUpdatesOnEditorFilesAsync: _ => Task.FromResult(UpdateStatus.Error),
            showDialog: dialogs.Add);
        Assert.Equal(WorkspaceActionStatus.RejectedShuttingDown, rejected);
        Assert.Empty(dialogs);
    }

    #endregion
}
