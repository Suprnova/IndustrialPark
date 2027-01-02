using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows.Forms;
using Xunit;
using IndustrialPark.Other;
using IndustrialPark.ArchiveEditors.Other;

namespace IndustrialParkTest.MainWindow;

public class WindowShowingTests
{
    [Fact]
    public void ShowDrawn_WithChildControl_DrawsItBeforeReturning() => RunOnSta(() =>
    {
        using var owner = new OffscreenForm();
        using var form = new OffscreenForm();
        var child = new Panel { Dock = DockStyle.Fill };
        bool drawn = false;
        child.Paint += (_, _) => drawn = true;
        form.Controls.Add(child);
        owner.Show();

        form.ShowDrawn(owner);

        Assert.True(form.Visible);
        Assert.Same(owner, form.Owner);
        Assert.True(drawn);
    });

    [Fact]
    public void ShowDrawn_WhenFormIsAlreadyDisposed_DoesNotThrow() => RunOnSta(() =>
    {
        using var owner = new OffscreenForm();
        using var form = new OffscreenForm();
        owner.Show();
        form.Dispose();

        var exception = Record.Exception((Action)(() => form.ShowDrawn(owner)));

        Assert.Null(exception);
        Assert.True(form.IsDisposed);
        Assert.False(form.IsHandleCreated);
    });

    [Fact]
    public void ShowDrawn_WhenFormDisposesDuringShow_ExitsCleanlyWithoutThrowing() => RunOnSta(() =>
    {
        using var owner = new OffscreenForm();
        using var form = new OffscreenForm(f => f.Dispose());
        owner.Show();

        var exception = Record.Exception((Action)(() => form.ShowDrawn(owner)));

        Assert.Null(exception);
        Assert.True(form.IsDisposed);
        Assert.False(form.IsHandleCreated);
    });

    [Fact]
    public void ShowDrawn_WhenShowThrowsAfterDisposingForm_PropagatesOriginalException() => RunOnSta(() =>
    {
        using var owner = new OffscreenForm();
        using var form = new OffscreenForm(f =>
        {
            f.Dispose();
            throw new InvalidOperationException("Simulated show failure");
        });
        owner.Show();

        var exception = Assert.Throws<InvalidOperationException>((Action)(() => form.ShowDrawn(owner)));

        Assert.Equal("Simulated show failure", exception.Message);
        Assert.True(form.IsDisposed);
        Assert.False(form.IsHandleCreated);
    });

    [Fact]
    public void ShowDrawn_WhenOwnerIsDisposed_ShowsUnownedFormWithoutThrowing() => RunOnSta(() =>
    {
        using var owner = new OffscreenForm();
        using var form = new OffscreenForm();
        var child = new Panel { Dock = DockStyle.Fill };
        bool drawn = false;
        child.Paint += (_, _) => drawn = true;
        form.Controls.Add(child);
        owner.Show();
        owner.Dispose();

        var exception = Record.Exception((Action)(() => form.ShowDrawn(owner)));

        Assert.Null(exception);
        Assert.True(form.Visible);
        Assert.Null(form.Owner);
        Assert.True(drawn);
    });

    [Fact]
    public void Resolve_WhenPreferredFormIsHidden_UsesItsVisibleOwner() => RunOnSta(() =>
    {
        using var owner = new OffscreenForm();
        using var hidden = new Form { Owner = owner };

        Assert.Same(hidden, ModalOwnerResolver.Resolve(hidden, () => null, () => null));

        owner.Show();

        Assert.Same(owner, ModalOwnerResolver.Resolve(hidden, () => null, () => null));
    });

    [Fact]
    public void ProgressWindow_WhenClosedBeforeDelay_IsNeverShown() => RunOnSta(() =>
    {
        using var owner = new OffscreenForm();
        using var progress = new WinFormsProgressBarAdapter(owner, "Quick work", cancellable: false, showDelayMilliseconds: 30_000);

        progress.Show();
        Application.DoEvents();

        Assert.False(progress.IsShown);
        progress.Close();
        Assert.False(progress.IsShown);
    });

    [Fact]
    public void ProgressWindow_WhenWorkOutlastsDelay_IsShownUntilClosed() => RunOnSta(() =>
    {
        using var owner = new OffscreenForm();
        using var progress = new WinFormsProgressBarAdapter(owner, "Slow work", cancellable: false, showDelayMilliseconds: 1);

        progress.Show();
        var waited = Stopwatch.StartNew();
        while (!progress.IsShown && waited.Elapsed < TimeSpan.FromSeconds(10))
        {
            Application.DoEvents();
            Thread.Sleep(1);
        }

        Assert.True(progress.IsShown);
        progress.Close();
        Assert.False(progress.IsShown);
    });

    [Fact]
    public void ShowIfDue_WhenDelayHasPassed_ShowsWindowWithoutMessageLoop() => RunOnSta(() =>
    {
        using var owner = new OffscreenForm();
        using var progress = new WinFormsProgressBarAdapter(owner, "Busy work", cancellable: false, showDelayMilliseconds: 1);

        progress.Show();
        Thread.Sleep(50);
        progress.ShowIfDue();

        Assert.True(progress.IsShown);
    });

    [Fact]
    public void ShowIfDue_BeforeDelayOrAfterClosing_KeepsWindowHidden() => RunOnSta(() =>
    {
        using var owner = new OffscreenForm();
        using var early = new WinFormsProgressBarAdapter(owner, "Quick work", cancellable: false, showDelayMilliseconds: 30_000);
        using var closed = new WinFormsProgressBarAdapter(owner, "Finished work", cancellable: false, showDelayMilliseconds: 1);

        early.ShowIfDue();
        early.Show();
        early.ShowIfDue();
        closed.Show();
        Thread.Sleep(50);
        closed.Close();
        closed.ShowIfDue();

        Assert.False(early.IsShown);
        Assert.False(closed.IsShown);
    });

    private sealed class OffscreenForm : OwnerFocusForm
    {
        private readonly Action<OffscreenForm> afterSetVisibleCore;

        public OffscreenForm(Action<OffscreenForm> afterSetVisibleCore = null)
        {
            this.afterSetVisibleCore = afterSetVisibleCore;
            StartPosition = FormStartPosition.Manual;
            Location = new Point(-20_000, -20_000);
            ShowInTaskbar = false;
        }

        protected override bool ShowWithoutActivation => true;

        protected override void SetVisibleCore(bool value)
        {
            base.SetVisibleCore(value);
            if (value)
                afterSetVisibleCore?.Invoke(this);
        }
    }

    private static void RunOnSta(Action test)
    {
        Exception failure = null;
        var thread = new Thread(() =>
        {
            try { test(); }
            catch (Exception exception) { failure = exception; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)));
        if (failure != null)
            ExceptionDispatchInfo.Throw(failure);
    }
}
