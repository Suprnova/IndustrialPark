using System;
using System.Windows.Forms;

namespace IndustrialPark
{
    public static class ModalOwnerResolver
    {
        public static IWin32Window Resolve(IWin32Window preferredOwner = null) =>
            Resolve(preferredOwner, () => Form.ActiveForm, () => Program.MainForm);

        internal static IWin32Window Resolve(
            IWin32Window preferredOwner,
            Func<IWin32Window> getActiveForm,
            Func<IWin32Window> getMainForm)
        {
            if (IsLiveOwner(preferredOwner))
                return preferredOwner;

            IWin32Window activeForm = getActiveForm?.Invoke();
            if (IsLiveOwner(activeForm))
                return activeForm;

            IWin32Window mainForm = getMainForm?.Invoke();
            if (IsLiveOwner(mainForm))
                return mainForm;

            return null;
        }

        internal static bool IsLiveOwner(IWin32Window owner)
        {
            if (owner == null)
                return false;

            if (owner is Control control)
                return !control.IsDisposed && !control.Disposing;

            try
            {
                return owner.Handle != IntPtr.Zero;
            }
            catch (ObjectDisposedException)
            {
                return false;
            }
        }
    }

    public static class MessageBox
    {
        public static DialogResult Show(string text)
        {
            return System.Windows.Forms.MessageBox.Show(text);
        }

        public static DialogResult Show(IWin32Window owner, string text)
        {
            var resolvedOwner = ModalOwnerResolver.Resolve(owner);
            return resolvedOwner != null
                ? System.Windows.Forms.MessageBox.Show(resolvedOwner, text)
                : System.Windows.Forms.MessageBox.Show(text);
        }

        public static DialogResult Show(string text, string caption, MessageBoxButtons buttons)
        {
            return System.Windows.Forms.MessageBox.Show(text, caption, buttons);
        }

        public static DialogResult Show(IWin32Window owner, string text, string caption, MessageBoxButtons buttons)
        {
            var resolvedOwner = ModalOwnerResolver.Resolve(owner);
            return resolvedOwner != null
                ? System.Windows.Forms.MessageBox.Show(resolvedOwner, text, caption, buttons)
                : System.Windows.Forms.MessageBox.Show(text, caption, buttons);
        }

        public static DialogResult Show(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon)
        {
            return System.Windows.Forms.MessageBox.Show(text, caption, buttons, icon);
        }

        public static DialogResult Show(IWin32Window owner, string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon)
        {
            var resolvedOwner = ModalOwnerResolver.Resolve(owner);
            return resolvedOwner != null
                ? System.Windows.Forms.MessageBox.Show(resolvedOwner, text, caption, buttons, icon)
                : System.Windows.Forms.MessageBox.Show(text, caption, buttons, icon);
        }
    }
}
