using Assimp;
using System;
using System.Windows.Forms;
using IndustrialPark.Other;

namespace IndustrialPark.Models;

public partial class ChooseTarget : Form
{
    public ChooseTarget()
    {
        InitializeComponent();
        using var context = new AssimpContext();
        formats = context.GetSupportedExportFormats();
    }

    ExportFormatDescription[] formats;

    private void ChooseTarget_Load(object sender, EventArgs e)
    {
        comboBoxFormat.BeginUpdate();
        try
        {
            comboBoxFormat.Items.Add("RenderWare Stream (raw BSP/DFF)");
            foreach (ExportFormatDescription f in formats)
                comboBoxFormat.Items.Add(f.Description);
        }
        finally
        {
            comboBoxFormat.EndUpdate();
        }

        comboBoxFormat.SelectedIndex = 0;
    }

    public static ExportFormatDescription GetExportFormat(string description)
    {
        using var context = new AssimpContext();
        ExportFormatDescription[] formats = context.GetSupportedExportFormats();

        foreach (ExportFormatDescription f in formats)
            if (f.Description.ToLower().Equals(description.ToLower()))
                return f;

        return null;
    }

    public static (bool ok, ExportFormatDescription format, string textureExtension) GetTarget(IWin32Window owner = null)
    {
        using ChooseTarget c = new ChooseTarget();
        DialogResult d = c.ShowDialog(ModalOwnerResolver.Resolve(owner));

        if (c.OKed || d == DialogResult.OK)
            return (true, c.comboBoxFormat.SelectedIndex == 0 ? null : c.formats[c.comboBoxFormat.SelectedIndex - 1], "." + c.textBoxExtension.Text);
        return (false, null, null);
    }

    bool OKed = false;
    private void ButtonOK_Click(object sender, EventArgs e)
    {
        OKed = true;
        Close();
    }

    private void ComboBoxFormat_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (comboBoxFormat.SelectedIndex == 0)
            groupBox2.Enabled = false;
        else
            groupBox2.Enabled = true;
    }
}
