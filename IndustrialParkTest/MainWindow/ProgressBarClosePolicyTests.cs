using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using System;
using System.Windows.Forms;
using Xunit;
using IndustrialPark.MainWindow;
using IndustrialPark.MainWindow.Forms;

namespace IndustrialParkTest.MainWindow;

public class ProgressBarClosePolicyTests
{
    [Fact]
    public void EvaluateCloseAction_WhenProgrammaticCloseAllowed_AlwaysReturnsAllowClose()
    {
        foreach (CloseReason reason in Enum.GetValues<CloseReason>())
        {
            Assert.Equal(
                ProgressBarCloseAction.AllowClose,
                ProgressBarClosePolicy.EvaluateCloseAction(allowProgrammaticClose: true, isCancellable: true, reason));
            Assert.Equal(
                ProgressBarCloseAction.AllowClose,
                ProgressBarClosePolicy.EvaluateCloseAction(allowProgrammaticClose: true, isCancellable: false, reason));
        }
    }

    [Fact]
    public void EvaluateCloseAction_UserClosing_Cancellable_ReturnsCancelOperationAndDeferClose()
    {
        Assert.Equal(
            ProgressBarCloseAction.CancelOperationAndDeferClose,
            ProgressBarClosePolicy.EvaluateCloseAction(
                allowProgrammaticClose: false,
                isCancellable: true,
                CloseReason.UserClosing));
    }

    [Fact]
    public void EvaluateCloseAction_UserClosing_NonCancellable_ReturnsBlockClose()
    {
        Assert.Equal(
            ProgressBarCloseAction.BlockClose,
            ProgressBarClosePolicy.EvaluateCloseAction(
                allowProgrammaticClose: false,
                isCancellable: false,
                CloseReason.UserClosing));
    }

    [Theory]
    [InlineData(CloseReason.None)]
    [InlineData(CloseReason.WindowsShutDown)]
    [InlineData(CloseReason.MdiFormClosing)]
    [InlineData(CloseReason.TaskManagerClosing)]
    [InlineData(CloseReason.FormOwnerClosing)]
    [InlineData(CloseReason.ApplicationExitCall)]
    public void EvaluateCloseAction_NonUserCloseReasons_Cancellable_ReturnsCancelOperationAndAllowClose(CloseReason closeReason)
    {
        Assert.Equal(
            ProgressBarCloseAction.CancelOperationAndAllowClose,
            ProgressBarClosePolicy.EvaluateCloseAction(
                allowProgrammaticClose: false,
                isCancellable: true,
                closeReason));
    }

    [Theory]
    [InlineData(CloseReason.None)]
    [InlineData(CloseReason.WindowsShutDown)]
    [InlineData(CloseReason.MdiFormClosing)]
    [InlineData(CloseReason.TaskManagerClosing)]
    [InlineData(CloseReason.FormOwnerClosing)]
    [InlineData(CloseReason.ApplicationExitCall)]
    public void EvaluateCloseAction_NonUserCloseReasons_NonCancellable_ReturnsAllowClose(CloseReason closeReason)
    {
        Assert.Equal(
            ProgressBarCloseAction.AllowClose,
            ProgressBarClosePolicy.EvaluateCloseAction(
                allowProgrammaticClose: false,
                isCancellable: false,
                closeReason));
    }

    [Fact]
    public void EvaluateCloseAction_AllNonUserCloseReasons_NeverBlockClose()
    {
        foreach (CloseReason reason in Enum.GetValues<CloseReason>())
        {
            if (reason == CloseReason.UserClosing)
                continue;

            ProgressBarCloseAction cancellableAction = ProgressBarClosePolicy.EvaluateCloseAction(false, true, reason);
            ProgressBarCloseAction nonCancellableAction = ProgressBarClosePolicy.EvaluateCloseAction(false, false, reason);

            Assert.Equal(ProgressBarCloseAction.CancelOperationAndAllowClose, cancellableAction);
            Assert.Equal(ProgressBarCloseAction.AllowClose, nonCancellableAction);
        }
    }

    [Theory]
    [InlineData(typeof(MainForm), false, false, false)]
    [InlineData(typeof(ArchiveEditor), false, false, false)]
    [InlineData(typeof(IndustrialPark.MainWindow.Forms.ProgressBar), false, false, false)]
    [InlineData(typeof(Form), false, false, true)]
    [InlineData(typeof(AssetIDGenerator), false, false, true)]
    [InlineData(typeof(Form), true, false, false)]
    [InlineData(typeof(Form), false, true, false)]
    [InlineData(typeof(Form), true, true, false)]
    [InlineData(typeof(AssetIDGenerator), true, false, false)]
    [InlineData(typeof(AssetIDGenerator), false, true, false)]
    [InlineData(null, false, false, false)]
    public void ShouldCloseFormInCloseMostForms_EvaluatesTypeAndLifecycleState(
        Type formType,
        bool isDisposed,
        bool isDisposing,
        bool expected)
    {
        Assert.Equal(expected, MainForm.ShouldCloseFormInCloseMostForms(formType, isDisposed, isDisposing));
    }

    [Fact]
    public void ShouldCloseFormInCloseMostForms_NullFormInstance_ReturnsFalse()
    {
        Assert.False(MainForm.ShouldCloseFormInCloseMostForms(null));
    }
}
