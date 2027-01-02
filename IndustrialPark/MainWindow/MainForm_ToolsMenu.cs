using IndustrialPark.ArchiveEditors;
using IndustrialPark.Other.Async;
using IndustrialPark.Scripting;
using IndustrialPark.SoundUtility;
using System;
using System.Linq;
using System.Windows.Forms;
using IndustrialPark.Other;
using IndustrialPark.ArchiveEditors.Dialogs;
using IndustrialPark.MainWindow.Forms;
using IndustrialPark.MainWindow.Other;

namespace IndustrialPark.MainWindow;

public partial class MainForm
{
    private void buildAndRunPS2ISOToolStripMenuItem_Click(object sender, EventArgs e)
    {
        Program.BuildISO = ToolWindowPresenter.ShowOrActivateSingleton(Program.BuildISO, () => new BuildISO(), this);
    }

    private void createGameCubeBannerToolStripMenuItem_Click(object sender, EventArgs e)
    {
        ToolWindowPresenter.TryShowNewOwned(this, () => new CreateGameCubeBanner());
    }

    private void scriptEditorToolStripMenuItem_Click(object sender, EventArgs e)
    {
        ToolWindowPresenter.TryShowNewOwned(this, () => new ScriptEditorForm());
    }

    private void stopSoundToolStripMenuItem_Click(object sender, EventArgs e)
    {
        SoundUtility_vgmstream.StopSound();
    }

    private void archiveComparerToolStripMenuItem_Click(object sender, EventArgs e)
    {
        using var comparer = new ArchiveComparerForm(Program.ArchiveManager);
        comparer.ShowDialog(ModalOwnerResolver.Resolve(this));
    }

    internal static bool IsOsInvocationException(Exception ex) =>
        OsActionHelper.IsOsInvocationException(ex);

    internal static bool TryRunOsAction(Action action, Action<Exception> onError = null) =>
        OsActionHelper.TryRunOsAction(action, onError);

    private void ensureAssociationsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (DialogResult.OK == MessageBox.Show(
            ModalOwnerResolver.Resolve(this),
            "Will set Industrial Park as default application for HIP, HOP and BNR (GameCube banner) file formats on registry.",
            "Associate HIP/HOP files",
            MessageBoxButtons.OKCancel,
            MessageBoxIcon.Information))
        {
            TryRunOsAction(
                () => FileAssociations.EnsureAssociationsSet(),
                ex => MessageBox.Show(ModalOwnerResolver.Resolve(this), $"Failed to set file associations:\n{ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
        }
    }

    private void setDolphinPathToolStripMenuItem_Click(object sender, EventArgs e)
    {
        using var openFile = new OpenFileDialog()
        {
            Filter = "Executables|*.exe",
            Title = "Please select your Dolphin executable or a shortcut"
        };

        if (openFile.ShowDialog(ModalOwnerResolver.Resolve(this)) == DialogResult.OK)
        {
            RemoteControl.DolphinPath = openFile.FileName;
            MessageBox.Show(ModalOwnerResolver.Resolve(this), $"Dolphin path set successfully:\n{RemoteControl.DolphinPath}", "Dolphin path set", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    private void viewControlsToolStripMenuItem_Click(object sender, EventArgs e)
    {
        Program.ViewControls = ToolWindowPresenter.ShowOrActivateSingleton(Program.ViewControls, () => new ViewControls(), this);
    }

    private void aboutToolStripMenuItem_Click(object sender, EventArgs e)
    {
        Program.AboutBox = ToolWindowPresenter.ShowOrActivateSingleton(Program.AboutBox, () => new AboutBox(), this);
    }

    private void viewLogToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (LiveFormGuard.IsLive(loggerBox))
        {
            loggerSyncCoordinator?.SetVisible(true);
            FlushLoggerBox();
        }
        ToolWindowPresenter.ShowOrActivateExisting(loggerBox, this, restoreIfMinimized: false);
    }

    internal static bool CanUpdateUndoBufferView(bool isOwnerLive, bool isUndoBoxLive) =>
        isOwnerLive && isUndoBoxLive;

    internal static bool TrySyncUndoBufferText(
        bool isOwnerLive,
        bool isUndoBoxLive,
        bool presented,
        Func<string> readUndoText,
        Action<string> writeUndoText)
    {
        ArgumentNullException.ThrowIfNull(readUndoText);
        ArgumentNullException.ThrowIfNull(writeUndoText);

        if (!presented || !CanUpdateUndoBufferView(isOwnerLive, isUndoBoxLive))
            return false;

        writeUndoText(readUndoText());
        return true;
    }

    private void viewUndoBufferToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (!LiveFormGuard.IsLive(this))
            return;

        bool hadLiveUndoBox = LiveFormGuard.IsLive(undoBox);
        undoBox = ToolWindowPresenter.ShowOrActivateSingleton(
            undoBox,
            () => new ScrollableMessageBox("Undo Buffer", string.Empty, true),
            this,
            restoreIfMinimized: false);

        bool presented = LiveFormGuard.IsLive(undoBox);
        if (presented && !hadLiveUndoBox && Program.UndoBuffer != null)
        {
            if (undoBoxChangedHandler != null)
                Program.UndoBuffer.Changed -= undoBoxChangedHandler;
            undoBoxChangedHandler = OnUndoBufferChanged;
            Program.UndoBuffer.Changed += undoBoxChangedHandler;
        }

        TrySyncUndoBufferText(
            isOwnerLive: LiveFormGuard.IsLive(this),
            isUndoBoxLive: LiveFormGuard.IsLive(undoBox),
            presented: presented && Program.UndoBuffer != null,
            readUndoText: () => Program.UndoBuffer.ToString(),
            writeUndoText: text => undoBox.richTextBox1.Text = text);
    }

    private void OnUndoBufferChanged()
    {
        if (Program.UndoBuffer == null || !CanUpdateUndoBufferView(LiveFormGuard.IsLive(this), LiveFormGuard.IsLive(undoBox)))
            return;

        string text = Program.UndoBuffer.ToString();
        UiThreadMarshaler.Post(this, () =>
        {
            if (CanUpdateUndoBufferView(LiveFormGuard.IsLive(this), LiveFormGuard.IsLive(undoBox)))
                undoBox.richTextBox1.Text = text;
        });
    }

    private void assetIDGeneratorToolStripMenuItem_Click(object sender, EventArgs e)
    {
        Program.AssetIDGenerator = ToolWindowPresenter.ShowOrActivateSingleton(Program.AssetIDGenerator, () => new AssetIDGenerator(), this);
    }

    private void connectMarkersToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (!LiveFormGuard.IsLive(markerConnector))
            markerConnector = new ConnectMarkers(() => ArchiveEditors.SelectMany(ae => ae.SelectedHosts).Where(h => Archives.EvilHopHostLookups.TryExtractMarkerPosition(h, out _)));

        if (markerConnector.SetupConnectMarkers())
        {
            ToolWindowPresenter.ShowOrActivateExisting(markerConnector, this);
        }
        else
        {
            MessageBox.Show(ModalOwnerResolver.Resolve(this), "You must have exactly 2 markers selected to use Connect Markers.");
            markerConnector.Hide();
        }
    }
}
