using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors;

public partial class ArchiveComparerForm : Form
{
    private readonly ArchiveEditorManager archiveEditorManager;
    private readonly EditorLifecycleHelper lifecycle = new();
    private readonly AsyncOperationRunner operationRunner = new();
    private readonly AsyncProgressCoordinator progressCoordinator;
    private bool closeAfterOperationCompletes;

    public ArchiveComparerForm(ArchiveEditorManager archiveEditorManager)
    {
        this.archiveEditorManager = archiveEditorManager ?? throw new ArgumentNullException(nameof(archiveEditorManager));
        InitializeComponent();
        progressCoordinator = lifecycle.Track(WinFormsAsyncProgress.CreateCoordinator(this, operationRunner));
        lifecycle.Track(operationRunner);
        try
        {
            PopulateArchiveSelectors();
        }
        catch
        {
            lifecycle.Dispose();
            throw;
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        switch (ArchiveComparerCoordinator.EvaluateCloseAction(progressCoordinator.IsRunning, e.CloseReason))
        {
            case ArchiveComparerCloseAction.CancelOperationAndDeferClose:
                e.Cancel = true;
                closeAfterOperationCompletes = true;
                lifecycle.CancelActiveOperations();
                break;

            case ArchiveComparerCloseAction.CancelOperationAndAllowClose:
            case ArchiveComparerCloseAction.AllowClose:
            default:
                closeAfterOperationCompletes = false;
                break;
        }

        base.OnFormClosing(e);
        lifecycle.CompleteClose(e.Cancel);
    }

    private void CompleteDeferredClose()
    {
        if (!closeAfterOperationCompletes || IsDisposed || Disposing)
            return;

        closeAfterOperationCompletes = false;
        try
        {
            Close();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void PopulateArchiveSelectors()
    {
        var editors = archiveEditorManager.ArchiveEditors
            .Where(archiveEditor => archiveEditor.archive != null)
            .Select(archiveEditor => new ArchiveEditorItem(archiveEditor))
            .ToArray();

        comboBoxSource.Items.AddRange(editors);
        comboBoxDestination.Items.AddRange(editors.Select(item => new ArchiveEditorItem(item.Editor)).ToArray());

        var defaults = ArchiveComparerCoordinator.ComputeSelectionDefaults(editors.Length);
        if (defaults.SourceIndex >= 0)
            comboBoxSource.SelectedIndex = defaults.SourceIndex;
        if (defaults.DestinationIndex >= 0)
            comboBoxDestination.SelectedIndex = defaults.DestinationIndex;

        buttonGenerate.Enabled = defaults.ActionsEnabled;
        buttonSaveDelta.Enabled = defaults.ActionsEnabled;
    }

    private async void buttonGenerate_Click(object sender, EventArgs e)
    {
        if (lifecycle.IsClosed || IsDisposed || Disposing || closeAfterOperationCompletes || progressCoordinator.IsRunning)
            return;

        if (!TryGetSelectedArchives(out var source, out var destination))
            return;

        if (lifecycle.IsClosed || IsDisposed || Disposing || closeAfterOperationCompletes)
            return;

        ArchiveComparisonSnapshot sourceSnapshot;
        ArchiveComparisonSnapshot destinationSnapshot;
        try
        {
            sourceSnapshot = ArchiveComparisonSnapshot.Capture(source);
            destinationSnapshot = ArchiveComparisonSnapshot.Capture(destination);
        }
        catch (Exception ex)
        {
            if (!lifecycle.IsClosed && !IsDisposed && !Disposing && !closeAfterOperationCompletes)
                System.Windows.Forms.MessageBox.Show(this, $"The archives could not be compared: {ex.Message}", "Archive Comparer", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        try
        {
            await progressCoordinator.RunAsync(
                "Comparing Archives",
                (_, ct) =>
                {
                    ct.ThrowIfCancellationRequested();
                    var comparison = new ArchiveComparer(sourceSnapshot, destinationSnapshot).Compare();
                    ct.ThrowIfCancellationRequested();
                    return Task.FromResult(ArchiveComparerCoordinator.BuildReport(comparison));
                },
                cancellable: true,
                initialProgress: OperationProgress.Indeterminate("Comparing archives..."),
                onSuccess: report =>
                {
                    if (!lifecycle.IsClosed && !IsDisposed && !Disposing && !closeAfterOperationCompletes)
                    {
                        textBoxReport.Text = report;
                        buttonSaveDelta.Enabled = true;
                    }
                },
                onError: ex =>
                {
                    if (!lifecycle.IsClosed && !IsDisposed && !Disposing && !closeAfterOperationCompletes)
                        System.Windows.Forms.MessageBox.Show(this, $"The archives could not be compared: {ex.Message}", "Archive Comparer", MessageBoxButtons.OK, MessageBoxIcon.Error);
                });
        }
        finally
        {
            CompleteDeferredClose();
        }
    }

    private async void buttonSaveDelta_Click(object sender, EventArgs e)
    {
        if (lifecycle.IsClosed || IsDisposed || Disposing || closeAfterOperationCompletes || progressCoordinator.IsRunning)
            return;

        if (!TryGetSelectedArchives(out var source, out var destination))
            return;

        if (lifecycle.IsClosed || IsDisposed || Disposing || closeAfterOperationCompletes)
            return;

        var saveDefaults = ArchiveComparerCoordinator.BuildDeltaSaveDefaults(destination.CurrentFilePath, destination.LevelName);
        using var saveFileDialog = new SaveFileDialog
        {
            AddExtension = true,
            DefaultExt = saveDefaults.DefaultExtension,
            Filter = "HIP/HOP files|*.hip;*.hop|All files|*.*",
            FileName = saveDefaults.FileName
        };

        if (saveFileDialog.ShowDialog(this) != DialogResult.OK)
            return;

        if (lifecycle.IsClosed || IsDisposed || Disposing || closeAfterOperationCompletes)
            return;

        ArchiveComparisonSnapshot sourceSnapshot;
        ArchiveComparisonSnapshot destinationSnapshot;
        try
        {
            sourceSnapshot = ArchiveComparisonSnapshot.Capture(source);
            destinationSnapshot = ArchiveComparisonSnapshot.Capture(destination);
        }
        catch (Exception ex)
        {
            if (!lifecycle.IsClosed && !IsDisposed && !Disposing && !closeAfterOperationCompletes)
                System.Windows.Forms.MessageBox.Show(this, $"The delta archive could not be saved: {ex.Message}", "Archive Comparer", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        string targetPath = saveFileDialog.FileName;
        try
        {
            await progressCoordinator.RunAsync(
                "Saving Delta Archive",
                (_, ct) =>
                {
                    ct.ThrowIfCancellationRequested();
                    var deltaArchive = new ArchiveComparer(sourceSnapshot, destinationSnapshot).CreateDeltaArchive();
                    try
                    {
                        ct.ThrowIfCancellationRequested();
                        deltaArchive.Save(targetPath);
                    }
                    finally
                    {
                        deltaArchive.Dispose();
                    }
                    return Task.CompletedTask;
                },
                cancellable: true,
                initialProgress: OperationProgress.Indeterminate("Creating and saving delta archive..."),
                onSuccess: () =>
                {
                    if (!lifecycle.IsClosed && !IsDisposed && !Disposing && !closeAfterOperationCompletes)
                        System.Windows.Forms.MessageBox.Show(this, "The delta archive was saved successfully.", "Archive Comparer", MessageBoxButtons.OK, MessageBoxIcon.Information);
                },
                onError: ex =>
                {
                    if (!lifecycle.IsClosed && !IsDisposed && !Disposing && !closeAfterOperationCompletes)
                        System.Windows.Forms.MessageBox.Show(this, $"The delta archive could not be saved: {ex.Message}", "Archive Comparer", MessageBoxButtons.OK, MessageBoxIcon.Error);
                });
        }
        finally
        {
            CompleteDeferredClose();
        }
    }

    private bool TryGetSelectedArchives(out Archive source, out Archive destination)
    {
        source = (comboBoxSource.SelectedItem as ArchiveEditorItem)?.Editor?.archive;
        destination = (comboBoxDestination.SelectedItem as ArchiveEditorItem)?.Editor?.archive;

        var validation = ArchiveComparerCoordinator.ValidateSelection(source, destination);
        if (!validation.IsValid)
        {
            System.Windows.Forms.MessageBox.Show(this, validation.WarningMessage, "Archive Comparer", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }

        return true;
    }

    private sealed class ArchiveEditorItem
    {
        public ArchiveEditor Editor { get; }

        public ArchiveEditorItem(ArchiveEditor editor) => Editor = editor;

        public override string ToString() => ArchiveComparerCoordinator.FormatArchiveLabel(Editor?.archive);
    }
}
