using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors;

public abstract partial class InternalEditor
{
    public void OpenWikiPage()
    {
        string url = InternalEditorActionHelper.BuildWikiUrl(assetHost, asset);
        if (string.IsNullOrWhiteSpace(url))
            return;

        InternalEditorActionHelper.TryOpenWikiUrl(
            url,
            startInfo =>
            {
                using var _ = System.Diagnostics.Process.Start(startInfo);
            },
            ex =>
            {
                if (!IsClosedOrDisposing)
                    MessageBox.Show(this, $"Unable to open wiki page '{url}': {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            });
    }

    protected void buttonFindCallers_Click(object sender, EventArgs e)
    {
        Program.EditorManager?.OpenWhoTargetsAssetEditors(GetAssetID());
    }

    protected void buttonHelp_Click(object sender, EventArgs e)
    {
        OpenWikiPage();
    }

    protected internal bool TryEditHeaderWithModalGuard(
        Func<AssetHost, AssetHost> editHeader,
        Action<AssetHost> openEditor)
    {
        if (Lifecycle == null ||
            !InternalEditorActionHelper.CanStartModalAction(
                Lifecycle.IsClosed,
                IsDisposed || Disposing,
                IsModalActionBusy,
                assetHost) ||
            archiveEditor == null)
        {
            return false;
        }

        EditorModalContext context = CaptureModalContext();
        return InternalEditorActionHelper.TryEditHeader(
            context.ExpectedHost,
            editHeader,
            openEditor,
            canOpenEditor: () => InternalEditorActionHelper.CanOpenEditorAfterHeaderEdit(
                context,
                IsModalActionBusy,
                archiveEditor.IsDisposed || archiveEditor.Disposing,
                archiveEditor.IsBusyOrClosing,
                AssetGeneration,
                assetHost,
                archiveEditor.archive,
                requireArchive: context.ExpectedArchive != null));
    }

    protected internal bool TryCopyToClipboardWithGuard(
        Func<AssetHost, Archive, string> serialize,
        Action<string> setClipboardText,
        Action<Exception> onError)
    {
        if (IsClosedOrDisposing || assetHost == null || archiveEditor?.archive == null || serialize == null)
            return false;

        try
        {
            var json = serialize(assetHost, archiveEditor.archive);
            if (json == null || IsClosedOrDisposing)
                return false;

            setClipboardText?.Invoke(json);
            return true;
        }
        catch (Exception ex)
        {
            if (!IsClosedOrDisposing)
                onError?.Invoke(ex);
            return false;
        }
    }

    protected void editHeaderToolStripMenuItem_Click(object sender, EventArgs e)
    {
        TryEditHeaderWithModalGuard(
            host => archiveEditor?.EditHeader(host),
            newHost => Program.EditorManager?.OpenAssetEditor(newHost, MousePosition));
    }

    protected void viewToolStripMenuItem_Click(object sender, EventArgs e)
    {
        InternalEditorActionHelper.TryViewHost(assetHost, Program.Renderer?.Camera, Program.Renderer?.Assets);
    }

    protected void copyToolStripMenuItem_Click(object sender, EventArgs e)
    {
        TryCopyToClipboardWithGuard(
            InternalEditorActionHelper.SerializeHostForClipboard,
            Clipboard.SetText,
            ex => MessageBox.Show(this, $"Unable to copy asset to clipboard: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
    }

    protected void copyHierarchyToolStripMenuItem_Click(object sender, EventArgs e)
    {
        TryCopyToClipboardWithGuard(
            (host, archive) => InternalEditorActionHelper.SerializeHostHierarchyForClipboard(host, archive),
            Clipboard.SetText,
            ex => MessageBox.Show(this, $"Unable to copy asset hierarchy to clipboard: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error));
    }

    protected void removeToolStripMenuItem_Click(object sender, EventArgs e)
    {
        EditorModalContext context = default;
        InternalEditorActionHelper.TryRunConfirmedAction(
            canStart: () =>
            {
                if (!InternalEditorActionHelper.CanStartModalAction(
                        Lifecycle.IsClosed,
                        IsDisposed || Disposing,
                        IsModalActionBusy,
                        assetHost) ||
                    archiveEditor == null)
                {
                    return false;
                }

                context = CaptureModalContext();
                return true;
            },
            confirm: () => MessageBox.Show(
                this,
                $"Are you sure you want to delete asset [{context.ExpectedHost.AssetID:X8}] {context.ExpectedHost.AssetName} ({AssetTypeContainer.AssetTypeToString(context.ExpectedHost.AssetType)})?",
                "Confirm asset removal",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning) == DialogResult.Yes,
            canApplyAfterConfirm: () =>
                CanContinueModalAction(context, requireArchive: context.ExpectedArchive != null) &&
                !IsModalActionBusy &&
                archiveEditor != null,
            apply: () =>
            {
                using (archiveEditor.BeginTransactionScope())
                {
                    archiveEditor.RemoveAssets([context.ExpectedHost.AssetID]);
                }
            },
            onError: ex =>
            {
                if (!IsClosedOrDisposing)
                    MessageBox.Show(this, $"Unable to remove asset: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            });
    }
}
