using RenderWareFile.Sections;
using System;
using System.Linq;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors
{
    public partial class InternalModelEditor
    {
        internal static readonly object[] CachedAtomicFlags = Enum.GetValues(typeof(AtomicFlags)).Cast<object>().ToArray();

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
            atomicsEditorOpen = true;
            buttonEditAtomics.Visible = false;
            SetupAtomicsBox();
        }

        private void RefreshAtomicsBoxIfOpen()
        {
            if (atomicsEditorOpen)
                SetupAtomicsBox();
        }

        private void SetupAtomicsBox()
        {
            tableLayoutPanelAtomics.SuspendLayout();
            try
            {
                ClearAndDisposeControls(tableLayoutPanelAtomics.Controls);
                var atomics = asset.AtomicFlags;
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
                if (!ModelEditorWorkflowCoordinator.CanStartEditorAction(Lifecycle.IsClosed, IsDisposed, progressCoordinator.IsRunning))
                    return;
                if (cb.SelectedItem is not AtomicFlags selectedFlag)
                    return;
                if (!ModelEditorWorkflowCoordinator.TryBuildUpdatedAtomicFlags(asset.AtomicFlags, index, selectedFlag, out var flags))
                    return;

                byte[] originalData = asset.Data?.ToArray();
                string assetName = asset.assetName;

                var result = await RunModelTransformAsync(
                    "Updating Atomic Flags",
                    $"Updating atomic flags for {assetName}...",
                    (_, ct) => ModelExportAndCollisionCoordinator.ApplyAtomicFlagsAsync(originalData, flags, ct),
                    onError: ex =>
                    {
                        RefreshAtomicsBoxIfOpen();
                        MessageBox.Show(this, $"Unable to update atomic flags: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    });

                if (result.Canceled && !Lifecycle.IsClosed && !IsDisposed)
                    RefreshAtomicsBoxIfOpen();
            };
            return cb;
        }
    }
}
