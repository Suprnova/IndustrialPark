using System.Windows.Forms;

namespace IndustrialPark.MainWindow.Forms
{
    public enum ProgressBarCloseAction
    {
        AllowClose,
        BlockClose,
        CancelOperationAndDeferClose,
        CancelOperationAndAllowClose,
    }

    public static class ProgressBarClosePolicy
    {
        public static ProgressBarCloseAction EvaluateCloseAction(
            bool allowProgrammaticClose,
            bool isCancellable,
            CloseReason closeReason)
        {
            if (allowProgrammaticClose)
                return ProgressBarCloseAction.AllowClose;

            if (closeReason == CloseReason.UserClosing)
                return isCancellable
                    ? ProgressBarCloseAction.CancelOperationAndDeferClose
                    : ProgressBarCloseAction.BlockClose;

            return isCancellable
                ? ProgressBarCloseAction.CancelOperationAndAllowClose
                : ProgressBarCloseAction.AllowClose;
        }
    }
}
