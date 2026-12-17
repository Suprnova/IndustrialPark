using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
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
        Platform? ResolveUnknownPlatform();
        void ReportDiagnostic(RandomizerDiagnostic diagnostic);
    }

    public sealed class HeadlessRandomizerHost : IRandomizerHost
    {
        private readonly ConcurrentQueue<RandomizerDiagnostic> diagnostics = new();
        private readonly UpdateStatus editorFilesUpdateStatus;
        private readonly Func<Platform?> resolveUnknownPlatform;
        private readonly Platform? defaultUnknownPlatform;

        public HeadlessRandomizerHost(
            IArchiveHost archiveHost = null,
            string editorFilesFolder = null,
            UpdateStatus editorFilesUpdateStatus = UpdateStatus.AlreadyUpToDate,
            Func<Platform?> resolveUnknownPlatform = null,
            Platform? defaultUnknownPlatform = null)
        {
            ArchiveHost = archiveHost ?? HeadlessArchiveHost.Instance;
            EditorFilesFolder = string.IsNullOrEmpty(editorFilesFolder)
                ? AutomaticUpdater.editorFilesFolder
                : editorFilesFolder;
            this.editorFilesUpdateStatus = editorFilesUpdateStatus;
            this.resolveUnknownPlatform = resolveUnknownPlatform;
            this.defaultUnknownPlatform = defaultUnknownPlatform;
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

        public Platform? ResolveUnknownPlatform() => resolveUnknownPlatform != null
            ? resolveUnknownPlatform()
            : defaultUnknownPlatform;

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

        public WinFormsRandomizerHost(IArchiveHost archiveHost = null, string editorFilesFolder = null)
        {
            this.archiveHost = archiveHost;
            this.editorFilesFolder = editorFilesFolder;
        }

        public IArchiveHost ArchiveHost => archiveHost ?? ArchiveHostDefaults.Current;

        public string EditorFilesFolder => string.IsNullOrEmpty(editorFilesFolder)
            ? AutomaticUpdater.editorFilesFolder
            : editorFilesFolder;

        public UpdateStatus CheckForUpdatesOnEditorFiles() => AutomaticUpdater.CheckForUpdatesOnEditorFiles(true);

        public Platform? ResolveUnknownPlatform() => ChoosePlatformDialog.GetPlatform();

        public void ReportDiagnostic(RandomizerDiagnostic diagnostic)
        {
            if (diagnostic != null && !string.IsNullOrEmpty(diagnostic.Message))
                MessageBox.Show(diagnostic.Message);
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
