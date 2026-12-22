using RenderWareFile.Sections;
using System;
using System.Linq;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors
{
    public partial class InternalModelEditor
    {
        internal static readonly object[] CachedAtomicFlags = Enum.GetValues(typeof(AtomicFlags)).Cast<object>().ToArray();
        private bool programChanging;

        private static void ClearAndDisposeControls(Control.ControlCollection controls)
        {
            if (controls.Count == 0)
                return;

            Control[] existing = new Control[controls.Count];
            controls.CopyTo(existing, 0);
            controls.Clear();
            foreach (Control control in existing)
                control.Dispose();
        }

        private void SetupTexturesBox()
        {
            flowLayoutPanelTextures.SuspendLayout();
            try
            {
                ClearAndDisposeControls(flowLayoutPanelTextures.Controls);
                var labels = asset.Textures
                    .OrderBy(s => s)
                    .Select(s => (Control)new Label() { Text = $"- {s}", Height = 16, AutoSize = true })
                    .ToArray();
                if (labels.Length > 0)
                    flowLayoutPanelTextures.Controls.AddRange(labels);
            }
            finally
            {
                flowLayoutPanelTextures.ResumeLayout(true);
            }
        }

        private void buttonEditAtomics_Click(object sender, EventArgs e)
        {
            if (!CanStartEditorAction(requireArchive: false))
                return;

            atomicsEditorOpen = true;
            buttonEditAtomics.Visible = false;
            SetupAtomicsBox();
        }

        private void RefreshAtomicsBoxIfOpen()
        {
            if (!atomicsEditorOpen || Lifecycle.IsClosed || IsDisposed)
                return;

            SetupAtomicsBox();
        }

        private void RestoreOrRefreshAtomicSelector(ComboBox cb, int index)
        {
            if (Lifecycle.IsClosed || IsDisposed)
                return;

            var currentFlags = asset?.AtomicFlags;
            if (currentFlags != null && index >= 0 && index < currentFlags.Length)
            {
                if (!cb.IsDisposed)
                {
                    programChanging = true;
                    try
                    {
                        cb.SelectedItem = currentFlags[index];
                    }
                    finally
                    {
                        programChanging = false;
                    }
                }
                return;
            }

            RefreshAtomicsBoxIfOpen();
        }

        private void SetupAtomicsBox()
        {
            tableLayoutPanelAtomics.SuspendLayout();
            try
            {
                ClearAndDisposeControls(tableLayoutPanelAtomics.Controls);
                var atomics = asset.AtomicFlags ?? [];
                tableLayoutPanelAtomics.RowCount = atomics.Length;
                for (int i = 0; i < atomics.Length; i++)
                {
                    tableLayoutPanelAtomics.Controls.Add(new Label()
                    {
                        Text = i.ToString(),
                        AutoSize = true,
                        Dock = DockStyle.Fill,
                        TextAlign = System.Drawing.ContentAlignment.MiddleLeft
                    }, 0, i);
                    tableLayoutPanelAtomics.Controls.Add(CreateComboBox(atomics[i], i), 1, i);
                }
            }
            finally
            {
                tableLayoutPanelAtomics.ResumeLayout(true);
            }
        }

        private ComboBox CreateComboBox(AtomicFlags a, int index)
        {
            var cb = new ComboBox()
            {
                Width = 134,
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            cb.Items.AddRange(CachedAtomicFlags);
            cb.SelectedItem = a;
            cb.SelectedIndexChanged += async (object sender, EventArgs e) =>
            {
                if (programChanging)
                    return;

                if (!ModelEditorWorkflowCoordinator.CanStartEditorAction(
                        Lifecycle.IsClosed,
                        IsDisposed,
                        Disposing,
                        progressCoordinator.IsRunning,
                        assetHost))
                {
                    if (ModelEditorWorkflowCoordinator.ShouldRefreshAtomicFlagsUi(Lifecycle.IsClosed, IsDisposed, executed: false, canceled: false, applied: false))
                        RestoreOrRefreshAtomicSelector(cb, index);
                    return;
                }

                if (cb.SelectedItem is not AtomicFlags selectedFlag)
                {
                    if (ModelEditorWorkflowCoordinator.ShouldRefreshAtomicFlagsUi(Lifecycle.IsClosed, IsDisposed, executed: false, canceled: false, applied: false))
                        RestoreOrRefreshAtomicSelector(cb, index);
                    return;
                }

                if (!ModelEditorWorkflowCoordinator.TryBuildUpdatedAtomicFlags(asset.AtomicFlags, index, selectedFlag, out var flags))
                {
                    if (ModelEditorWorkflowCoordinator.ShouldRefreshAtomicFlagsUi(Lifecycle.IsClosed, IsDisposed, executed: false, canceled: false, applied: false))
                        RestoreOrRefreshAtomicSelector(cb, index);
                    return;
                }

                EditorModalContext context = CaptureModalContext();
                byte[] originalData = asset.Data?.ToArray();
                string assetName = asset.assetName;
                bool applied = false;
                bool refreshedOnError = false;

                var result = await RunModelTransformAsync(
                    "Updating Atomic Flags",
                    $"Updating atomic flags for {assetName}...",
                    (_, ct) => ModelExportAndCollisionCoordinator.ApplyAtomicFlagsAsync(originalData, flags, ct),
                    onAfterApply: _ => applied = true,
                    onError: ex =>
                    {
                        refreshedOnError = true;
                        RefreshAtomicsBoxIfOpen();
                        MessageBox.Show(this, $"Unable to update atomic flags: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    },
                    modalContext: context);

                if (!refreshedOnError && ModelEditorWorkflowCoordinator.ShouldRefreshAtomicFlagsUi(
                        Lifecycle.IsClosed,
                        IsDisposed,
                        result.Executed,
                        result.Canceled,
                        applied))
                {
                    RefreshAtomicsBoxIfOpen();
                }
            };
            return cb;
        }
    }
}
