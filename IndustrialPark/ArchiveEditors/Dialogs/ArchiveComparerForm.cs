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
    private readonly ArchiveComparerSession comparisonSession = new();
    private ArchiveEditor trackedSourceEditor;
    private ArchiveEditor trackedDestinationEditor;
    private bool closeAfterOperationCompletes;

    public ArchiveComparerForm(ArchiveEditorManager archiveEditorManager)
    {
        this.archiveEditorManager = archiveEditorManager ?? throw new ArgumentNullException(nameof(archiveEditorManager));
        InitializeComponent();
        progressCoordinator = lifecycle.Track(WinFormsAsyncProgress.CreateCoordinator(this, operationRunner));
        lifecycle.Track(operationRunner);
        lifecycle.Track(comparisonSession);
        lifecycle.OnConfirmedClose(DetachTrackedEditors);
        comboBoxSource.SelectedIndexChanged += OnArchiveSelectionChanged;
        comboBoxDestination.SelectedIndexChanged += OnArchiveSelectionChanged;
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

    private bool CanShowModalDialog() =>
        !lifecycle.IsClosed && !IsDisposed && !Disposing && !closeAfterOperationCompletes;

    private static ArchiveComparerEditorState GetEditorState(ArchiveEditor editor)
    {
        if (editor == null)
            return new ArchiveComparerEditorState(null);

        bool isDisposed = editor.IsDisposed || editor.Disposing;
        bool isBusyOrClosing = isDisposed || editor.IsBusyOrClosing;
        Archive archive = isDisposed ? null : editor.archive;
        return new ArchiveComparerEditorState(archive, isBusyOrClosing, isDisposed);
    }

    private void PopulateArchiveSelectors()
    {
        var editors = archiveEditorManager.ArchiveEditors
            .Where(archiveEditor => ArchiveComparerCoordinator.IsEditorSelectable(GetEditorState(archiveEditor)))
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

    private void OnArchiveSelectionChanged(object sender, EventArgs e) => InvalidateComparisonCache();

    private void OnTrackedEditorMutated() => comparisonSession.Invalidate();

    private void OnTrackedEditorStateChanged(ArchiveRefreshKind _) => comparisonSession.Invalidate();

    private void OnTrackedEditorClosedOrDisposed(object sender, EventArgs e) => comparisonSession.Invalidate();

    private void InvalidateComparisonCache()
    {
        comparisonSession.Invalidate();
        DetachTrackedEditors();
    }

    private void TrackSelectedEditors(ArchiveEditor sourceEditor, ArchiveEditor destinationEditor)
    {
        if (ReferenceEquals(trackedSourceEditor, sourceEditor) &&
            ReferenceEquals(trackedDestinationEditor, destinationEditor))
        {
            return;
        }

        DetachTrackedEditors();

        trackedSourceEditor = sourceEditor;
        trackedDestinationEditor = destinationEditor;

        AttachEditorInvalidationEvents(trackedSourceEditor);
        if (!ReferenceEquals(trackedSourceEditor, trackedDestinationEditor))
            AttachEditorInvalidationEvents(trackedDestinationEditor);
    }

    private void DetachTrackedEditors()
    {
        var oldSource = trackedSourceEditor;
        var oldDestination = trackedDestinationEditor;
        trackedSourceEditor = null;
        trackedDestinationEditor = null;

        DetachEditorInvalidationEvents(oldSource);
        if (!ReferenceEquals(oldSource, oldDestination))
            DetachEditorInvalidationEvents(oldDestination);
    }

    private void AttachEditorInvalidationEvents(ArchiveEditor editor)
    {
        if (editor == null)
            return;

        editor.ChangesMade += OnTrackedEditorMutated;
        editor.ArchiveStateChanged += OnTrackedEditorStateChanged;
        editor.FormClosed += OnTrackedEditorClosedOrDisposed;
        editor.Disposed += OnTrackedEditorClosedOrDisposed;
    }

    private void DetachEditorInvalidationEvents(ArchiveEditor editor)
    {
        if (editor == null)
            return;

        editor.ChangesMade -= OnTrackedEditorMutated;
        editor.ArchiveStateChanged -= OnTrackedEditorStateChanged;
        editor.FormClosed -= OnTrackedEditorClosedOrDisposed;
        editor.Disposed -= OnTrackedEditorClosedOrDisposed;
    }

    private bool IsSelectionStillCurrent(
        ArchiveEditor expectedSourceEditor,
        Archive expectedSource,
        ArchiveEditor expectedDestinationEditor,
        Archive expectedDestination)
    {
        if (!CanShowModalDialog())
            return false;

        var currentSourceEditor = (comboBoxSource.SelectedItem as ArchiveEditorItem)?.Editor;
        var currentDestinationEditor = (comboBoxDestination.SelectedItem as ArchiveEditorItem)?.Editor;
        if (!ReferenceEquals(currentSourceEditor, expectedSourceEditor) ||
            !ReferenceEquals(currentDestinationEditor, expectedDestinationEditor))
        {
            return false;
        }

        var sourceState = GetEditorState(expectedSourceEditor);
        var destinationState = GetEditorState(expectedDestinationEditor);
        return !sourceState.IsDisposed &&
            !destinationState.IsDisposed &&
            ReferenceEquals(sourceState.Archive, expectedSource) &&
            ReferenceEquals(destinationState.Archive, expectedDestination);
    }

    private async void buttonGenerate_Click(object sender, EventArgs e)
    {
        if (!CanShowModalDialog() || progressCoordinator.IsRunning)
            return;

        if (!TryGetSelectedArchives(out var sourceEditor, out var source, out var destinationEditor, out var destination))
            return;

        if (!CanShowModalDialog() || progressCoordinator.IsRunning)
            return;

        ArchiveComparisonSnapshotInput sourceInput;
        ArchiveComparisonSnapshotInput destinationInput;
        long captureVersion;
        try
        {
            TrackSelectedEditors(sourceEditor, destinationEditor);
            captureVersion = comparisonSession.PrepareComparison(source, destination, out sourceInput, out destinationInput);
        }
        catch (Exception ex)
        {
            InvalidateComparisonCache();
            if (CanShowModalDialog())
                MessageBox.Show(ModalOwnerResolver.Resolve(this), $"The archives could not be compared: {ex.Message}", "Archive Comparer", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        try
        {
            await progressCoordinator.RunAsync(
                "Comparing Archives",
                (_, ct) => Task.FromResult(ArchiveComparerSession.ExecuteComparison(sourceInput, destinationInput, ct)),
                cancellable: true,
                initialProgress: OperationProgress.Indeterminate("Comparing archives..."),
                onSuccess: result =>
                {
                    if (CanShowModalDialog())
                    {
                        if (IsSelectionStillCurrent(sourceEditor, source, destinationEditor, destination))
                        {
                            comparisonSession.TryStoreComparison(
                                captureVersion,
                                source,
                                destination,
                                result.DestinationSnapshot,
                                result.Comparison);
                        }

                        textBoxReport.Text = result.Report;
                        buttonSaveDelta.Enabled = true;
                    }
                },
                onError: ex =>
                {
                    if (CanShowModalDialog())
                        MessageBox.Show(ModalOwnerResolver.Resolve(this), $"The archives could not be compared: {ex.Message}", "Archive Comparer", MessageBoxButtons.OK, MessageBoxIcon.Error);
                });
        }
        finally
        {
            CompleteDeferredClose();
        }
    }

    private async void buttonSaveDelta_Click(object sender, EventArgs e)
    {
        if (!CanShowModalDialog() || progressCoordinator.IsRunning)
            return;

        if (!TryGetSelectedArchives(out var sourceEditor, out var source, out var destinationEditor, out var destination))
            return;

        if (!CanShowModalDialog() || progressCoordinator.IsRunning)
            return;

        var saveDefaults = ArchiveComparerCoordinator.BuildDeltaSaveDefaults(destination.CurrentFilePath, destination.LevelName);
        using var saveFileDialog = new SaveFileDialog
        {
            AddExtension = true,
            DefaultExt = saveDefaults.DefaultExtension,
            Filter = "HIP/HOP files|*.hip;*.hop|All files|*.*",
            FileName = saveDefaults.FileName
        };

        if (saveFileDialog.ShowDialog(ModalOwnerResolver.Resolve(this)) != DialogResult.OK)
            return;

        if (!CanShowModalDialog())
            return;

        var revalidation = ArchiveComparerCoordinator.RevalidateSelectionAfterDialog(
            progressCoordinator.IsRunning,
            source,
            GetEditorState(sourceEditor),
            destination,
            GetEditorState(destinationEditor));
        if (!revalidation.IsValid)
        {
            if (CanShowModalDialog())
                MessageBox.Show(ModalOwnerResolver.Resolve(this), revalidation.WarningMessage, "Archive Comparer", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        bool hasCachedComparison = comparisonSession.TryGetCachedComparison(
            source,
            destination,
            out ArchiveComparisonSnapshot cachedDestinationSnapshot,
            out ArchiveComparisonResult cachedComparison);

        ArchiveComparisonSnapshotInput sourceInput = null;
        ArchiveComparisonSnapshotInput destinationInput = null;
        long captureVersion = 0;

        if (!hasCachedComparison)
        {
            try
            {
                TrackSelectedEditors(sourceEditor, destinationEditor);
                captureVersion = comparisonSession.PrepareComparison(source, destination, out sourceInput, out destinationInput);
            }
            catch (Exception ex)
            {
                InvalidateComparisonCache();
                if (CanShowModalDialog())
                    MessageBox.Show(ModalOwnerResolver.Resolve(this), $"The delta archive could not be saved: {ex.Message}", "Archive Comparer", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
        }

        string targetPath = saveFileDialog.FileName;
        try
        {
            await progressCoordinator.RunAsync(
                "Saving Delta Archive",
                (_, ct) => Task.FromResult(ArchiveComparerSession.ExecuteSaveDelta(
                    cachedDestinationSnapshot,
                    cachedComparison,
                    sourceInput,
                    destinationInput,
                    (deltaArchive, token) =>
                    {
                        token.ThrowIfCancellationRequested();
                        deltaArchive.Save(targetPath);
                    },
                    ct)),
                cancellable: true,
                initialProgress: OperationProgress.Indeterminate("Creating and saving delta archive..."),
                onSuccess: result =>
                {
                    if (!result.UsedCachedComparison &&
                        IsSelectionStillCurrent(sourceEditor, source, destinationEditor, destination))
                    {
                        comparisonSession.TryStoreComparison(
                            captureVersion,
                            source,
                            destination,
                            result.DestinationSnapshot,
                            result.Comparison);
                    }

                    if (CanShowModalDialog())
                        MessageBox.Show(ModalOwnerResolver.Resolve(this), "The delta archive was saved successfully.", "Archive Comparer", MessageBoxButtons.OK, MessageBoxIcon.Information);
                },
                onError: ex =>
                {
                    if (CanShowModalDialog())
                        MessageBox.Show(ModalOwnerResolver.Resolve(this), $"The delta archive could not be saved: {ex.Message}", "Archive Comparer", MessageBoxButtons.OK, MessageBoxIcon.Error);
                });
        }
        finally
        {
            CompleteDeferredClose();
        }
    }

    private bool TryGetSelectedArchives(
        out ArchiveEditor sourceEditor,
        out Archive source,
        out ArchiveEditor destinationEditor,
        out Archive destination)
    {
        sourceEditor = (comboBoxSource.SelectedItem as ArchiveEditorItem)?.Editor;
        destinationEditor = (comboBoxDestination.SelectedItem as ArchiveEditorItem)?.Editor;

        var sourceState = GetEditorState(sourceEditor);
        var destinationState = GetEditorState(destinationEditor);

        var validation = ArchiveComparerCoordinator.ValidateSelection(sourceState, destinationState);
        if (!validation.IsValid)
        {
            source = null;
            destination = null;
            if (CanShowModalDialog())
                MessageBox.Show(ModalOwnerResolver.Resolve(this), validation.WarningMessage, "Archive Comparer", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }

        source = (Archive)sourceState.Archive;
        destination = (Archive)destinationState.Archive;
        return true;
    }

    private sealed class ArchiveEditorItem
    {
        public ArchiveEditor Editor { get; }

        public ArchiveEditorItem(ArchiveEditor editor) => Editor = editor;

        public override string ToString()
        {
            if (Editor == null || Editor.IsDisposed || Editor.Disposing)
                return ArchiveComparerCoordinator.ClosedArchiveLabel;
            return ArchiveComparerCoordinator.FormatArchiveLabel(Editor.archive);
        }
    }
}
