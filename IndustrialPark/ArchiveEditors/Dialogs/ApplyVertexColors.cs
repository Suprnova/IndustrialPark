using IndustrialPark.Archives;
using IndustrialPark.Assets.Colors;
using SharpDX;
using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using IndustrialPark.Other;
using IndustrialPark.AssetEditors;

namespace IndustrialPark.ArchiveEditors.Dialogs
{
    public partial class ApplyVertexColors : Form
    {
        public ApplyVertexColors()
        {
            InitializeComponent();

            numericUpDownX.Minimum = decimal.MinValue;
            numericUpDownY.Minimum = decimal.MinValue;
            numericUpDownZ.Minimum = decimal.MinValue;
            numericUpDownW.Minimum = decimal.MinValue;

            numericUpDownX.Maximum = decimal.MaxValue;
            numericUpDownY.Maximum = decimal.MaxValue;
            numericUpDownZ.Maximum = decimal.MaxValue;
            numericUpDownW.Maximum = decimal.MaxValue;

            comboBoxOperation.Items.AddRange(Enum.GetValues(typeof(Operation)).Cast<object>().ToArray());

            comboBoxOperation.SelectedIndex = 0;

            UpdateColorPreview();
        }

        internal static System.Drawing.Color ComputePreviewColor(decimal x, decimal y, decimal z) =>
            System.Drawing.Color.FromArgb(
                255,
                ClampChannelToByte(x),
                ClampChannelToByte(y),
                ClampChannelToByte(z));

        private static int ClampChannelToByte(decimal value)
        {
            if (value <= 0m)
                return 0;
            if (value >= 1m)
                return 255;
            return (int)(value * 255m);
        }

        private void UpdateColorPreview()
        {
            // TODO: Fix scaling on non-100% display scale for the color preview
            pnlColorPreview.BackColor = ComputePreviewColor(
                numericUpDownX.Value,
                numericUpDownY.Value,
                numericUpDownZ.Value);
        }

        public static (Vector4?, Operation) GetColor(IWin32Window owner = null)
        {
            using ApplyVertexColors edit = new ApplyVertexColors();
            edit.ShowDialog(ModalOwnerResolver.Resolve(owner));

            if (edit.OK)
                return (new Vector4((float)edit.numericUpDownX.Value, (float)edit.numericUpDownY.Value, (float)edit.numericUpDownZ.Value, (float)edit.numericUpDownW.Value),
                    (Operation)edit.comboBoxOperation.SelectedItem);
            return (null, 0);
        }

        private bool OK = false;

        private void button1_Click(object sender, EventArgs e)
        {
            OK = true;
            Close();
        }

        private void button2_Click(object sender, EventArgs e)
        {
            Close();
        }

        private void numericUpDown_ValueChanged(object sender, EventArgs e)
        {
            UpdateColorPreview();
        }

        private void ApplyVertexColors_Shown(object sender, EventArgs e)
        {
            UpdateColorPreview();
        }

        private void colorPickerBtn_Click(object sender, EventArgs e)
        {
            var (result, color) = AssetColorEditor.GetColorFromDialog(ComputePreviewColor(
                numericUpDownX.Value,
                numericUpDownY.Value,
                numericUpDownZ.Value), this);

            if (result == DialogResult.OK)
            {
                numericUpDownX.Value = (decimal)color.R / 255;
                numericUpDownY.Value = (decimal)color.G / 255;
                numericUpDownZ.Value = (decimal)color.B / 255;
            }
        }
    }
}
