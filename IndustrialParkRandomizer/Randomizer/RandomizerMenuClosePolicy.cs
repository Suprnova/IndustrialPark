using System.Windows.Forms;

namespace IndustrialPark.Randomizer
{
    public enum RandomizerCloseAction
    {
        AllowClose,
        CancelRunAndDeferClose,
        CancelRunAndAllowClose
    }

    public static class RandomizerMenuClosePolicy
    {
        public static RandomizerCloseAction EvaluateCloseAction(bool isRunning, CloseReason closeReason)
        {
            if (!isRunning)
                return RandomizerCloseAction.AllowClose;

            if (closeReason == CloseReason.UserClosing)
                return RandomizerCloseAction.CancelRunAndDeferClose;

            return RandomizerCloseAction.CancelRunAndAllowClose;
        }
    }
}
