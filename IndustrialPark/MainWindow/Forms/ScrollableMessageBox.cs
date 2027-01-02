using System.Windows.Forms;
using IndustrialPark.Other;

namespace IndustrialPark.MainWindow.Forms
{
    public partial class ScrollableMessageBox : OwnerFocusForm
    {
        public ScrollableMessageBox(string title, string text, bool preventClosing = false)
        {
            InitializeComponent();

            Text = title;
            richTextBox1.Text = text;
            this.preventClosing = preventClosing;
        }

        private readonly bool preventClosing;

        protected override bool HideOnUserClose => preventClosing;
    }
}
