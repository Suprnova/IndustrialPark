using IndustrialPark.Async;
using System;
using System.Windows.Forms;

namespace IndustrialPark
{
    /// <summary>
    /// Creates WinForms <see cref="UpdatePromptCallbacks"/> that route <see cref="Control"/>
    /// state checks and <see cref="MessageBox.Show"/> calls through <see cref="UiThreadMarshaler"/>
    /// so background threads never access WinForms controls directly.
    /// </summary>
    internal static class WinFormsUpdatePromptAdapter
    {
        internal static UpdatePromptCallbacks CreateWinForms(IWin32Window owner = null)
        {
            if (owner is Control control)
            {
                return Create(
                    marshalAction: action => UiThreadMarshaler.Invoke(control, action),
                    marshalConfirm: func => UiThreadMarshaler.InvokeOrDefault(control, func, defaultValue: false),
                    showConfirm: (message, title) => ShowConfirmDialog(ResolveLiveOwnerOnUiThread(control), message, title),
                    showInfo: message => ShowInfoDialog(ResolveLiveOwnerOnUiThread(control), message),
                    showError: message => ShowErrorDialog(ResolveLiveOwnerOnUiThread(control), message));
            }

            return Create(
                marshalAction: action =>
                {
                    action();
                    return true;
                },
                marshalConfirm: func => func(),
                showConfirm: (message, title) => ShowConfirmDialog(owner, message, title),
                showInfo: message => ShowInfoDialog(owner, message),
                showError: message => ShowErrorDialog(owner, message));
        }

        internal static UpdatePromptCallbacks Create(
            Func<Action, bool> marshalAction,
            Func<Func<bool>, bool> marshalConfirm,
            Func<string, string, bool> showConfirm,
            Action<string> showInfo,
            Action<string> showError)
        {
            ArgumentNullException.ThrowIfNull(marshalAction);
            ArgumentNullException.ThrowIfNull(marshalConfirm);
            ArgumentNullException.ThrowIfNull(showConfirm);
            ArgumentNullException.ThrowIfNull(showInfo);
            ArgumentNullException.ThrowIfNull(showError);

            return new UpdatePromptCallbacks
            {
                Confirm = (message, title) => marshalConfirm(() => showConfirm(message, title)),
                ShowInfo = message => marshalAction(() => showInfo(message)),
                ShowError = message => marshalAction(() => showError(message)),
            };
        }

        internal static UiMarshalAction EvaluateControlDispatch(
            bool isDisposed,
            bool disposing,
            bool isHandleCreated,
            bool invokeRequired,
            bool isCanceled = false) =>
            UiThreadMarshaler.Evaluate(
                isDisposed: isDisposed,
                disposing: disposing,
                isHandleCreated: isHandleCreated,
                invokeRequired: invokeRequired,
                isCanceled: isCanceled);

        internal static bool CanUseControlAsDialogOwner(bool isDisposed, bool disposing, bool isHandleCreated) =>
            !isDisposed && !disposing && isHandleCreated;

        private static IWin32Window ResolveLiveOwnerOnUiThread(Control control) =>
            control != null && CanUseControlAsDialogOwner(control.IsDisposed, control.Disposing, control.IsHandleCreated)
                ? control
                : null;

        private static bool ShowConfirmDialog(IWin32Window owner, string message, string title)
        {
            DialogResult result = owner != null
                ? MessageBox.Show(owner, message, title, MessageBoxButtons.YesNo, MessageBoxIcon.Information)
                : MessageBox.Show(message, title, MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            return result == DialogResult.Yes;
        }

        private static void ShowInfoDialog(IWin32Window owner, string message)
        {
            if (owner != null)
                MessageBox.Show(owner, message);
            else
                MessageBox.Show(message);
        }

        private static void ShowErrorDialog(IWin32Window owner, string message)
        {
            if (owner != null)
                MessageBox.Show(owner, message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            else
                MessageBox.Show(message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
