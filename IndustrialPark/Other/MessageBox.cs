using System.Windows.Forms;

namespace IndustrialPark
{
    public static class MessageBox
    {
        public static DialogResult Show(string text)
        {
            return System.Windows.Forms.MessageBox.Show(text);
        }

        public static DialogResult Show(IWin32Window owner, string text)
        {
            return owner != null
                ? System.Windows.Forms.MessageBox.Show(owner, text)
                : System.Windows.Forms.MessageBox.Show(text);
        }

        public static DialogResult Show(string text, string caption, MessageBoxButtons buttons)
        {
            return System.Windows.Forms.MessageBox.Show(text, caption, buttons);
        }

        public static DialogResult Show(IWin32Window owner, string text, string caption, MessageBoxButtons buttons)
        {
            return owner != null
                ? System.Windows.Forms.MessageBox.Show(owner, text, caption, buttons)
                : System.Windows.Forms.MessageBox.Show(text, caption, buttons);
        }

        public static DialogResult Show(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon)
        {
            return System.Windows.Forms.MessageBox.Show(text, caption, buttons, icon);
        }

        public static DialogResult Show(IWin32Window owner, string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon)
        {
            return owner != null
                ? System.Windows.Forms.MessageBox.Show(owner, text, caption, buttons, icon)
                : System.Windows.Forms.MessageBox.Show(text, caption, buttons, icon);
        }
    }
}
