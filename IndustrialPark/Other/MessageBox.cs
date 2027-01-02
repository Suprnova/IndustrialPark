using System;
using System.Threading;
using System.Windows.Forms;

namespace IndustrialPark.Other
{
    public static class ModalOwnerResolver
    {
        internal delegate DialogResult CommonDialogShowHandler(CommonDialog dialog, IWin32Window resolvedOwner);

        private static readonly AsyncLocal<CommonDialogShowHandler> testCommonDialogShowHandler = new();
        private static readonly AsyncLocal<Func<IWin32Window, IWin32Window>> testCommonDialogOwnerResolver = new();

        internal static IDisposable OverrideCommonDialogForTesting(
            CommonDialogShowHandler showHandler,
            Func<IWin32Window, IWin32Window> ownerResolver = null)
        {
            ArgumentNullException.ThrowIfNull(showHandler);

            var previousHandler = testCommonDialogShowHandler.Value;
            var previousResolver = testCommonDialogOwnerResolver.Value;
            testCommonDialogShowHandler.Value = showHandler;
            testCommonDialogOwnerResolver.Value = ownerResolver;
            return new CommonDialogTestOverrideScope(previousHandler, previousResolver);
        }

        private sealed class CommonDialogTestOverrideScope(
            CommonDialogShowHandler previousHandler,
            Func<IWin32Window, IWin32Window> previousResolver) : IDisposable
        {
            private bool disposed;

            public void Dispose()
            {
                if (disposed)
                    return;

                disposed = true;
                testCommonDialogShowHandler.Value = previousHandler;
                testCommonDialogOwnerResolver.Value = previousResolver;
            }
        }

        public static IWin32Window Resolve(IWin32Window preferredOwner = null) =>
            Resolve(preferredOwner, () => Form.ActiveForm, () => Program.MainForm);

        public static DialogResult ShowDialog(CommonDialog dialog, IWin32Window preferredOwner = null)
        {
            ArgumentNullException.ThrowIfNull(dialog);

            IWin32Window resolvedOwner = testCommonDialogOwnerResolver.Value != null
                ? testCommonDialogOwnerResolver.Value(preferredOwner)
                : Resolve(preferredOwner);

            if (testCommonDialogShowHandler.Value is { } handler)
                return handler(dialog, resolvedOwner);

            return resolvedOwner != null
                ? dialog.ShowDialog(resolvedOwner)
                : dialog.ShowDialog();
        }

        internal static IWin32Window Resolve(
            IWin32Window preferredOwner,
            Func<IWin32Window> getActiveForm,
            Func<IWin32Window> getMainForm)
        {
            IWin32Window resolvedPreferred = NormalizeOwner(preferredOwner);
            if (resolvedPreferred != null)
                return resolvedPreferred;

            IWin32Window resolvedActive = NormalizeOwner(getActiveForm?.Invoke());
            if (resolvedActive != null)
                return resolvedActive;

            IWin32Window resolvedMain = NormalizeOwner(getMainForm?.Invoke());
            if (resolvedMain != null)
                return resolvedMain;

            return null;
        }

        private static IWin32Window NormalizeOwner(IWin32Window candidate)
        {
            if (candidate == null)
                return null;

            if (candidate is Control control)
            {
                Form topLevelForm = FindLiveTopLevelForm(control);
                if (topLevelForm == null)
                    return null;

                // A window that isn't shown can't take the focus back when the dialog closes, but its owner can.
                if (!topLevelForm.Visible &&
                    topLevelForm.Owner is { Visible: true, TopLevel: true, IsDisposed: false, Disposing: false } visibleOwner)
                {
                    return visibleOwner;
                }

                return topLevelForm;
            }

            return IsLiveOwner(candidate) ? candidate : null;
        }

        private static Form FindLiveTopLevelForm(Control control)
        {
            Control current = control;
            while (current != null)
            {
                if (current.IsDisposed || current.Disposing)
                    return null;

                if (current is Form form && form.TopLevel)
                    return form;

                current = current.Parent;
            }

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
        internal delegate DialogResult ShowHandler(
            IWin32Window resolvedOwner,
            string text,
            string caption,
            MessageBoxButtons? buttons,
            MessageBoxIcon? icon,
            MessageBoxDefaultButton? defaultButton);

        private static readonly AsyncLocal<ShowHandler> testShowHandler = new();
        private static readonly AsyncLocal<Func<IWin32Window, IWin32Window>> testOwnerResolver = new();

        internal static IDisposable OverrideForTesting(
            ShowHandler showHandler,
            Func<IWin32Window, IWin32Window> ownerResolver = null)
        {
            ArgumentNullException.ThrowIfNull(showHandler);

            var previousHandler = testShowHandler.Value;
            var previousResolver = testOwnerResolver.Value;
            testShowHandler.Value = showHandler;
            testOwnerResolver.Value = ownerResolver;
            return new TestOverrideScope(previousHandler, previousResolver);
        }

        private static IWin32Window ResolveOwner(IWin32Window owner) =>
            testOwnerResolver.Value != null
                ? testOwnerResolver.Value(owner)
                : ModalOwnerResolver.Resolve(owner);

        private sealed class TestOverrideScope(
            ShowHandler previousHandler,
            Func<IWin32Window, IWin32Window> previousResolver) : IDisposable
        {
            private bool disposed;

            public void Dispose()
            {
                if (disposed)
                    return;

                disposed = true;
                testShowHandler.Value = previousHandler;
                testOwnerResolver.Value = previousResolver;
            }
        }

        public static DialogResult Show(string text) =>
            Show(null, text);

        public static DialogResult Show(IWin32Window owner, string text)
        {
            var resolvedOwner = ResolveOwner(owner);
            if (testShowHandler.Value is { } handler)
                return handler(resolvedOwner, text, null, null, null, null);

            return resolvedOwner != null
                ? System.Windows.Forms.MessageBox.Show(resolvedOwner, text)
                : System.Windows.Forms.MessageBox.Show(text);
        }

        public static DialogResult Show(string text, string caption, MessageBoxButtons buttons) =>
            Show(null, text, caption, buttons);

        public static DialogResult Show(IWin32Window owner, string text, string caption, MessageBoxButtons buttons)
        {
            var resolvedOwner = ResolveOwner(owner);
            if (testShowHandler.Value is { } handler)
                return handler(resolvedOwner, text, caption, buttons, null, null);

            return resolvedOwner != null
                ? System.Windows.Forms.MessageBox.Show(resolvedOwner, text, caption, buttons)
                : System.Windows.Forms.MessageBox.Show(text, caption, buttons);
        }

        public static DialogResult Show(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon) =>
            Show(null, text, caption, buttons, icon);

        public static DialogResult Show(IWin32Window owner, string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon)
        {
            var resolvedOwner = ResolveOwner(owner);
            if (testShowHandler.Value is { } handler)
                return handler(resolvedOwner, text, caption, buttons, icon, null);

            return resolvedOwner != null
                ? System.Windows.Forms.MessageBox.Show(resolvedOwner, text, caption, buttons, icon)
                : System.Windows.Forms.MessageBox.Show(text, caption, buttons, icon);
        }

        public static DialogResult Show(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon, MessageBoxDefaultButton defaultButton) =>
            Show(null, text, caption, buttons, icon, defaultButton);

        public static DialogResult Show(IWin32Window owner, string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon, MessageBoxDefaultButton defaultButton)
        {
            var resolvedOwner = ResolveOwner(owner);
            if (testShowHandler.Value is { } handler)
                return handler(resolvedOwner, text, caption, buttons, icon, defaultButton);

            return resolvedOwner != null
                ? System.Windows.Forms.MessageBox.Show(resolvedOwner, text, caption, buttons, icon, defaultButton)
                : System.Windows.Forms.MessageBox.Show(text, caption, buttons, icon, defaultButton);
        }
    }
}
