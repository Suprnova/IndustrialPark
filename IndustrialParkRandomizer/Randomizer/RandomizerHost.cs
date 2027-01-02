using IndustrialPark.ArchiveEditors;
using IndustrialPark.ArchiveEditors.Dialogs;
using IndustrialPark.Archives;
using IndustrialPark.Other.Async;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using IndustrialPark.Other;
using IndustrialPark.ArchiveEditors.Other;
using MessageBox = IndustrialPark.Other.MessageBox;
using ProgressBar = IndustrialPark.MainWindow.Forms.ProgressBar;

namespace IndustrialPark.Randomizer
{
    public enum RandomizerDiagnosticSeverity
    {
        Info,
        Warning,
        Error
    }

    public static class RandomizerDiagnosticCodes
    {
        public const string UnplacedScoobyPowerups = "UnplacedScoobyPowerups";
        public const string UnsatisfiableScoobyPowerups = "UnsatisfiableScoobyPowerups";
    }

    public sealed record RandomizerDiagnostic(
        string Code,
        string Message,
        RandomizerDiagnosticSeverity Severity = RandomizerDiagnosticSeverity.Warning,
        IReadOnlyList<uint> AssetIds = null);

    public interface IRandomizerHost
    {
        IArchiveHost ArchiveHost { get; }
        string EditorFilesFolder { get; }
        UpdateStatus CheckForUpdatesOnEditorFiles();
        Task<UpdateStatus> CheckForUpdatesOnEditorFilesAsync(CancellationToken cancellationToken = default) =>
            cancellationToken.IsCancellationRequested
                ? Task.FromResult(UpdateStatus.UserDeclined)
                : Task.FromResult(CheckForUpdatesOnEditorFiles());
        GameVersion? ResolveUnknownGame(IReadOnlyList<GameVersion> candidates);
        Platform? ResolveUnknownPlatform();
        void ReportDiagnostic(RandomizerDiagnostic diagnostic);
    }

    public sealed class HeadlessRandomizerHost : IRandomizerHost
    {
        private readonly ConcurrentQueue<RandomizerDiagnostic> diagnostics = new();
        private readonly UpdateStatus editorFilesUpdateStatus;
        private readonly Func<IReadOnlyList<GameVersion>, GameVersion?> resolveUnknownGame;
        private readonly GameVersion? defaultUnknownGame;
        private readonly Func<Platform?> resolveUnknownPlatform;
        private readonly Platform defaultUnknownPlatform;

        public HeadlessRandomizerHost(
            IArchiveHost archiveHost = null,
            string editorFilesFolder = null,
            UpdateStatus editorFilesUpdateStatus = UpdateStatus.AlreadyUpToDate,
            Func<Platform?> resolveUnknownPlatform = null,
            Platform defaultUnknownPlatform = Platform.GameCube,
            Func<IReadOnlyList<GameVersion>, GameVersion?> resolveUnknownGame = null,
            GameVersion? defaultUnknownGame = null)
        {
            ArchiveHost = archiveHost ?? HeadlessArchiveHost.Instance;
            EditorFilesFolder = string.IsNullOrEmpty(editorFilesFolder)
                ? AutomaticUpdater.editorFilesFolder
                : editorFilesFolder;
            this.editorFilesUpdateStatus = editorFilesUpdateStatus;
            this.resolveUnknownPlatform = resolveUnknownPlatform;
            this.defaultUnknownPlatform = defaultUnknownPlatform;
            this.resolveUnknownGame = resolveUnknownGame;
            this.defaultUnknownGame = defaultUnknownGame;
        }

        public IArchiveHost ArchiveHost { get; }
        public string EditorFilesFolder { get; }

        public IReadOnlyList<RandomizerDiagnostic> Diagnostics => diagnostics.ToArray();

        public IReadOnlyList<RandomizerDiagnostic> Warnings =>
            diagnostics.Where(d => d.Severity == RandomizerDiagnosticSeverity.Warning).ToArray();

        public void ClearDiagnostics()
        {
            while (diagnostics.TryDequeue(out _)) { }
        }

        public UpdateStatus CheckForUpdatesOnEditorFiles() => editorFilesUpdateStatus;

        public Task<UpdateStatus> CheckForUpdatesOnEditorFilesAsync(CancellationToken cancellationToken = default) =>
            cancellationToken.IsCancellationRequested
                ? Task.FromResult(UpdateStatus.UserDeclined)
                : Task.FromResult(editorFilesUpdateStatus);

        public GameVersion? ResolveUnknownGame(IReadOnlyList<GameVersion> candidates) =>
            resolveUnknownGame != null
                ? resolveUnknownGame(candidates)
                : defaultUnknownGame;

        public Platform? ResolveUnknownPlatform() => resolveUnknownPlatform?.Invoke() ?? defaultUnknownPlatform;

        public void ReportDiagnostic(RandomizerDiagnostic diagnostic)
        {
            if (diagnostic != null)
                diagnostics.Enqueue(diagnostic);
        }
    }

    public sealed class WinFormsRandomizerHost : IRandomizerHost
    {
        public static WinFormsRandomizerHost Instance { get; } = new();

        private readonly IArchiveHost archiveHost;
        private readonly string editorFilesFolder;
        private readonly Control owner;
        private readonly CancellationToken cancellationToken;
        private readonly UpdateStatus? preflightEditorFilesUpdateStatus;
        private readonly Func<UpdateStatus> checkForUpdatesOnEditorFiles;
        private readonly Func<CancellationToken, Task<UpdateStatus>> checkForUpdatesOnEditorFilesAsync;
        private readonly Func<IReadOnlyList<GameVersion>, GameVersion?> resolveUnknownGameDialog;
        private readonly Func<Platform?> resolveUnknownPlatformDialog;
        private readonly Action<string> showDiagnosticMessage;
        private readonly Func<Control, Func<GameVersion?>, CancellationToken, GameVersion?> marshalGame;
        private readonly Func<Control, Func<Platform?>, CancellationToken, Platform?> marshalPlatform;
        private readonly Func<Control, Action, CancellationToken, bool> marshalAction;

        public WinFormsRandomizerHost(
            IArchiveHost archiveHost = null,
            string editorFilesFolder = null,
            Control owner = null,
            CancellationToken cancellationToken = default,
            UpdateStatus? preflightEditorFilesUpdateStatus = null)
            : this(
                archiveHost,
                editorFilesFolder,
                owner,
                cancellationToken,
                resolveUnknownPlatformDialog: null,
                showDiagnosticMessage: null,
                marshalPlatform: null,
                marshalAction: null,
                resolveUnknownGameDialog: null,
                marshalGame: null,
                preflightEditorFilesUpdateStatus: preflightEditorFilesUpdateStatus,
                checkForUpdatesOnEditorFiles: null,
                checkForUpdatesOnEditorFilesAsync: null)
        {
        }

        internal WinFormsRandomizerHost(
            IArchiveHost archiveHost,
            string editorFilesFolder,
            Control owner,
            CancellationToken cancellationToken,
            Func<Platform?> resolveUnknownPlatformDialog,
            Action<string> showDiagnosticMessage,
            Func<Control, Func<Platform?>, CancellationToken, Platform?> marshalPlatform,
            Func<Control, Action, CancellationToken, bool> marshalAction,
            Func<IReadOnlyList<GameVersion>, GameVersion?> resolveUnknownGameDialog = null,
            Func<Control, Func<GameVersion?>, CancellationToken, GameVersion?> marshalGame = null,
            UpdateStatus? preflightEditorFilesUpdateStatus = null,
            Func<UpdateStatus> checkForUpdatesOnEditorFiles = null,
            Func<CancellationToken, Task<UpdateStatus>> checkForUpdatesOnEditorFilesAsync = null)
        {
            this.archiveHost = archiveHost;
            this.editorFilesFolder = editorFilesFolder;
            this.owner = owner;
            this.cancellationToken = cancellationToken;
            this.preflightEditorFilesUpdateStatus = preflightEditorFilesUpdateStatus;
            this.checkForUpdatesOnEditorFiles = checkForUpdatesOnEditorFiles;
            this.checkForUpdatesOnEditorFilesAsync = checkForUpdatesOnEditorFilesAsync
                ?? (ct => AutomaticUpdater.CheckForUpdatesOnEditorFilesAsync(true, ct, owner: owner));
            this.resolveUnknownGameDialog = resolveUnknownGameDialog ?? (candidates => ChooseGame.GetGame(candidates, owner));
            this.resolveUnknownPlatformDialog = resolveUnknownPlatformDialog ?? (() => ChoosePlatformDialog.GetPlatform(owner));
            this.showDiagnosticMessage = showDiagnosticMessage ?? CreateDefaultDiagnosticMessageHandler(owner);
            this.marshalGame = marshalGame ?? ((ctrl, fn, ct) => UiThreadMarshaler.InvokeOrDefault(ctrl, fn, ct, defaultValue: null));
            this.marshalPlatform = marshalPlatform ?? ((ctrl, fn, ct) => UiThreadMarshaler.InvokeOrDefault(ctrl, fn, ct, defaultValue: null));
            this.marshalAction = marshalAction ?? UiThreadMarshaler.Invoke;
        }

        internal static Action<string> CreateDefaultDiagnosticMessageHandler(
            Control owner,
            Action<IWin32Window, string> showOwnedMessage = null,
            Action<string> showOwnerlessMessage = null,
            Func<Control, bool> isOwnerDisposed = null)
        {
            Action<IWin32Window, string> owned = showOwnedMessage ?? ((window, message) => MessageBox.Show(window, message));
            Action<string> ownerless = showOwnerlessMessage ?? (message => MessageBox.Show(message));
            Func<Control, bool> checkDisposed = isOwnerDisposed ?? (control => control.IsDisposed);

            return message =>
            {
                if (owner != null && !checkDisposed(owner))
                    owned(owner, message);
                else
                    ownerless(message);
            };
        }

        internal static void ShowDialogMessage(IWin32Window owner, RandomizerDialogMessage dialog)
        {
            if (dialog == null)
                return;

            MessageBoxIcon icon = dialog.Kind switch
            {
                RandomizerNoticeKind.Information => MessageBoxIcon.Information,
                RandomizerNoticeKind.Warning => MessageBoxIcon.Warning,
                RandomizerNoticeKind.Error => MessageBoxIcon.Error,
                _ => MessageBoxIcon.None
            };
            MessageBox.Show(owner, dialog.Message, dialog.Title, MessageBoxButtons.OK, icon);
        }

        internal static void ShowErrorWithLiveOwner(Control owner, string message, string title)
        {
            IWin32Window liveOwner = owner != null && !owner.IsDisposed && owner.IsHandleCreated ? owner : null;
            MessageBox.Show(liveOwner, message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        internal static void ShowStartupNotice(
            IWin32Window owner,
            RandomizerStartupNotice notice,
            string settingsPath,
            Randomizer_JSON_Settings startupSettings)
        {
            if (notice == null || notice.Kind == RandomizerStartupNoticeKind.None)
                return;

            if (notice.Kind == RandomizerStartupNoticeKind.FirstRun)
            {
                MessageBox.Show(owner, notice.Message);
                if (notice.ShouldSaveDefaultSettings)
                {
                    RandomizerIoResult saveResult = RandomizerSettingsStore.SaveMenuSettings(settingsPath, startupSettings);
                    if (!saveResult.Succeeded)
                        System.Diagnostics.Debug.WriteLine($"Failed to initialize randomizer settings: {saveResult.ErrorMessage}");
                }
            }
            else if (notice.Kind == RandomizerStartupNoticeKind.SettingsWarning)
            {
                MessageBox.Show(owner, notice.Message, notice.Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        internal static string ShowOpenFileDialog(IWin32Window owner, string filter, string title = null)
        {
            using var openFile = new OpenFileDialog { Filter = filter, Title = title ?? string.Empty };
            return openFile.ShowDialog(ModalOwnerResolver.Resolve(owner)) == DialogResult.OK ? openFile.FileName : null;
        }

        internal static string ShowSaveFileDialog(IWin32Window owner, string filter)
        {
            using var saveFile = new SaveFileDialog { Filter = filter };
            return saveFile.ShowDialog(ModalOwnerResolver.Resolve(owner)) == DialogResult.OK ? saveFile.FileName : null;
        }

        internal static void CloseProgressBarSafe(Control owner, ProgressBar progressBar)
        {
            if (progressBar == null)
                return;

            void CloseAndDispose()
            {
                if (progressBar.IsDisposed)
                    return;

                try
                {
                    if (progressBar.IsHandleCreated)
                        progressBar.CompleteAndClose();
                }
                catch (ObjectDisposedException) { }
                catch (InvalidOperationException) { }

                try
                {
                    progressBar.Dispose();
                }
                catch (ObjectDisposedException) { }
            }

            if (!UiThreadMarshaler.Invoke(progressBar, CloseAndDispose) &&
                !UiThreadMarshaler.Invoke(owner, CloseAndDispose) &&
                !progressBar.IsDisposed &&
                !progressBar.InvokeRequired)
            {
                CloseAndDispose();
            }
        }

        public IArchiveHost ArchiveHost => archiveHost ?? ArchiveHostDefaults.Current;

        public string EditorFilesFolder => string.IsNullOrEmpty(editorFilesFolder)
            ? AutomaticUpdater.editorFilesFolder
            : editorFilesFolder;

        public UpdateStatus CheckForUpdatesOnEditorFiles()
        {
            if (cancellationToken.IsCancellationRequested)
                return UpdateStatus.UserDeclined;

            if (preflightEditorFilesUpdateStatus.HasValue)
                return preflightEditorFilesUpdateStatus.Value;

            if (checkForUpdatesOnEditorFiles != null)
                return checkForUpdatesOnEditorFiles();

            return UpdateStatus.AlreadyUpToDate;
        }

        public async Task<UpdateStatus> CheckForUpdatesOnEditorFilesAsync(CancellationToken cancellationToken = default)
        {
            if (this.cancellationToken.IsCancellationRequested || cancellationToken.IsCancellationRequested)
                return UpdateStatus.UserDeclined;

            if (preflightEditorFilesUpdateStatus.HasValue)
                return preflightEditorFilesUpdateStatus.Value;

            using CancellationTokenSource linkedCts =
                this.cancellationToken.CanBeCanceled && cancellationToken.CanBeCanceled
                    ? CancellationTokenSource.CreateLinkedTokenSource(this.cancellationToken, cancellationToken)
                    : null;
            CancellationToken effectiveToken = linkedCts?.Token
                ?? (cancellationToken.CanBeCanceled ? cancellationToken : this.cancellationToken);

            try
            {
                return await checkForUpdatesOnEditorFilesAsync(effectiveToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (effectiveToken.IsCancellationRequested)
            {
                return UpdateStatus.UserDeclined;
            }
        }

        public GameVersion? ResolveUnknownGame(IReadOnlyList<GameVersion> candidates)
        {
            if (cancellationToken.IsCancellationRequested)
                return null;

            if (owner != null)
                return marshalGame(owner, () => resolveUnknownGameDialog(candidates), cancellationToken);

            return resolveUnknownGameDialog(candidates);
        }

        public Platform? ResolveUnknownPlatform()
        {
            if (cancellationToken.IsCancellationRequested)
                return null;

            if (owner != null)
                return marshalPlatform(owner, resolveUnknownPlatformDialog, cancellationToken);

            return resolveUnknownPlatformDialog();
        }

        public void ReportDiagnostic(RandomizerDiagnostic diagnostic)
        {
            if (diagnostic == null || string.IsNullOrEmpty(diagnostic.Message) || cancellationToken.IsCancellationRequested)
                return;

            if (owner != null)
            {
                marshalAction(owner, () => showDiagnosticMessage(diagnostic.Message), cancellationToken);
                return;
            }

            showDiagnosticMessage(diagnostic.Message);
        }
    }

    public sealed class NullProgressBar : IProgressBar
    {
        public static NullProgressBar Instance { get; } = new();

        private NullProgressBar()
        {
        }

        public void SetProgressBar(int min, int max, int step)
        {
        }

        public void PerformStep(string label = "")
        {
        }
    }
}
