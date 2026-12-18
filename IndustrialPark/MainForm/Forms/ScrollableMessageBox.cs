using System.Windows.Forms;

namespace IndustrialPark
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
