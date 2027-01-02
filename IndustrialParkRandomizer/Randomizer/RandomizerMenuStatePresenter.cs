using System;
using System.IO;
using IndustrialPark.Other;

namespace IndustrialPark.Randomizer
{
    public enum RandomizerNoticeKind
    {
        None,
        Information,
        Warning,
        Error
    }

    public sealed record RandomizerDialogMessage(
        string Title,
        string Message,
        RandomizerNoticeKind Kind);

    public enum RandomizerStartupNoticeKind
    {
        None,
        FirstRun,
        SettingsWarning
    }

    public sealed record RandomizerStartupNotice(
        RandomizerStartupNoticeKind Kind,
        string Title,
        string Message,
        bool ShouldSaveDefaultSettings);

    public sealed record RandomizerMenuViewState(
        int? SelectedGameIndex,
        string PathStatusText,
        bool CanRun,
        string SeedText,
        string SeedLabelText);

    public static class RandomizerMenuStatePresenter
    {
        internal const string FirstRunMessage =
            "It appears this is your first time using Industrial Park's Randomizer.\nPlease consult the documentation on the Heavy Iron Modding Wiki to understand how to use the tool if you haven't already.";

        public static int? ClampGameIndex(int gameIndex, int gameCount) =>
            gameIndex >= 0 && gameIndex < gameCount ? gameIndex : null;

        public static (string PathStatusText, bool CanRun) FormatPathStatus(
            bool isHmmMode,
            string heavyModManagerPath,
            string mainDolPath,
            Func<string, bool> fileExists = null)
        {
            Func<string, bool> exists = fileExists ?? File.Exists;

            if (isHmmMode)
            {
                if (!string.IsNullOrEmpty(heavyModManagerPath) && exists(heavyModManagerPath))
                    return ("Heavy Mod Manager path: " + Path.GetDirectoryName(heavyModManagerPath), true);

                return ("Heavy Mod Manager path not set", false);
            }

            if (!string.IsNullOrEmpty(mainDolPath) && exists(mainDolPath))
                return ("sys folder path: " + Path.GetDirectoryName(mainDolPath), true);

            return ("sys folder path not set", false);
        }

        public static string FormatSeedLabel(uint seed) => "Seed: " + seed.ToString();

        public static RandomizerMenuViewState BuildViewState(
            int gameIndex,
            int gameCount,
            bool isHmmMode,
            string heavyModManagerPath,
            string mainDolPath,
            string seedText,
            uint seed,
            Func<string, bool> fileExists = null)
        {
            int? selectedGameIndex = ClampGameIndex(gameIndex, gameCount);
            (string pathStatusText, bool canRun) = FormatPathStatus(isHmmMode, heavyModManagerPath, mainDolPath, fileExists);
            return new RandomizerMenuViewState(
                SelectedGameIndex: selectedGameIndex,
                PathStatusText: pathStatusText,
                CanRun: canRun,
                SeedText: seedText ?? string.Empty,
                SeedLabelText: FormatSeedLabel(seed));
        }

        public static RandomizerStartupNotice ClassifyStartupNotice(RandomizerSettingsLoadResult loadResult)
        {
            if (loadResult == null)
                return new RandomizerStartupNotice(RandomizerStartupNoticeKind.None, null, null, false);

            if (loadResult.IsFirstRun)
            {
                return new RandomizerStartupNotice(
                    RandomizerStartupNoticeKind.FirstRun,
                    string.Empty,
                    FirstRunMessage,
                    ShouldSaveDefaultSettings: true);
            }

            if (!loadResult.Succeeded)
            {
                string message = string.IsNullOrWhiteSpace(loadResult.ErrorMessage)
                    ? "Failed to load randomizer settings. Default settings will be used."
                    : loadResult.ErrorMessage;
                return new RandomizerStartupNotice(
                    RandomizerStartupNoticeKind.SettingsWarning,
                    "Settings Warning",
                    message,
                    ShouldSaveDefaultSettings: false);
            }

            return new RandomizerStartupNotice(RandomizerStartupNoticeKind.None, null, null, false);
        }

        public static RandomizerDialogMessage CreateRunResultDialog(RandomizerRunResult result)
        {
            if (result == null)
                return null;

            return result.Status switch
            {
                RandomizerRunStatus.Succeeded => new RandomizerDialogMessage(
                    "Randomization Complete",
                    result.Message ?? string.Empty,
                    RandomizerNoticeKind.Information),
                RandomizerRunStatus.Canceled => new RandomizerDialogMessage(
                    "Randomization Canceled",
                    string.IsNullOrEmpty(result.Message) ? "Randomization was canceled." : result.Message,
                    RandomizerNoticeKind.Information),
                RandomizerRunStatus.Failed => new RandomizerDialogMessage(
                    "Randomization Error",
                    string.IsNullOrEmpty(result.Message) ? "Randomization failed." : result.Message,
                    RandomizerNoticeKind.Error),
                _ => null
            };
        }

        public static RandomizerDialogMessage CreateEditorFilesUpdateDialog(UpdateStatus status) =>
            status switch
            {
                UpdateStatus.AlreadyUpToDate => new RandomizerDialogMessage(
                    "Info",
                    "Editor files are already up to date.",
                    RandomizerNoticeKind.Information),
                UpdateStatus.Error => new RandomizerDialogMessage(
                    "Error",
                    "Failed to download or update editor files.",
                    RandomizerNoticeKind.Error),
                _ => null
            };
    }
}
