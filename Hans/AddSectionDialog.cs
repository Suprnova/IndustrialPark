using System;
using System.Windows.Forms;

namespace IndustrialPark.SaveFile
{
    public partial class AddSectionDialog : Form
    {
        public AddSectionDialog()
        {
            InitializeComponent();

            foreach (SaveFileSection s in Enum.GetValues(typeof(SaveFileSection)))
                comboBox1.Items.Add(s);

            if (comboBox1.Items.Count > 0)
                comboBox1.SelectedIndex = 0;
        }

        public SaveFileSection section;
        public bool OKed;

        private void comboBox1_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (comboBox1.SelectedItem is SaveFileSection selected)
                section = selected;
        }

        private void buttonAdd_Click(object sender, EventArgs e)
        {
            if (comboBox1.SelectedItem is not SaveFileSection selected)
                return;

            section = selected;
            OKed = true;
            Close();
        }

        private void buttonCancel_Click(object sender, EventArgs e)
        {
            OKed = false;
            Close();
        }
    }
}
