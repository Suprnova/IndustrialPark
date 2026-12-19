using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Async;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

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
            this.resolveUnknownGameDialog = resolveUnknownGameDialog ?? ChooseGame.GetGame;
            this.resolveUnknownPlatformDialog = resolveUnknownPlatformDialog ?? ChoosePlatformDialog.GetPlatform;
            this.showDiagnosticMessage = showDiagnosticMessage ?? (message => MessageBox.Show(message));
            this.marshalGame = marshalGame ?? ((ctrl, fn, ct) => UiThreadMarshaler.InvokeOrDefault(ctrl, fn, ct, defaultValue: null));
            this.marshalPlatform = marshalPlatform ?? ((ctrl, fn, ct) => UiThreadMarshaler.InvokeOrDefault(ctrl, fn, ct, defaultValue: null));
            this.marshalAction = marshalAction ?? UiThreadMarshaler.Invoke;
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
