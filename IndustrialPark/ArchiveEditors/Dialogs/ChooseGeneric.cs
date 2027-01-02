using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using IndustrialPark.Other;

namespace IndustrialPark.ArchiveEditors.Dialogs
{
    public partial class ChooseGeneric<T> : Form where T : Enum
    {
        public static (T selected, bool ok) Get(IWin32Window owner = null) => Get(Enum.GetValues(typeof(T)).Cast<T>(), owner);

        public static (T selected, bool ok) Get(IEnumerable<T> options, IWin32Window owner = null)
        {
            using var dialog = new ChooseGeneric<T>(options);
            return dialog.ShowDialog(ModalOwnerResolver.Resolve(owner)) == DialogResult.OK ? ((T)dialog.Selection, true) : (default, false);
        }

        private object Selection => comboBoxItems.SelectedItem;

        private ChooseGeneric(IEnumerable<T> options)
        {
            if (options == null || !options.Any())
                throw new ArgumentException("Must have options to select from.");

            InitializeComponent();

            comboBoxItems.BeginUpdate();
            try
            {
                comboBoxItems.Items.Clear();
                foreach (T t in options)
                    comboBoxItems.Items.Add(t);
            }
            finally
            {
                comboBoxItems.EndUpdate();
            }
            comboBoxItems.SelectedIndex = 0;
        }

        private void buttonOK_Click(object sender, EventArgs e)
        {
            Close();
        }

        private void buttonCancel_Click(object sender, EventArgs e)
        {
            Close();
        }
    }
}
