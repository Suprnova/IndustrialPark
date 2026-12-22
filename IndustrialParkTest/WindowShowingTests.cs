using IndustrialPark;
using System;
using System.Drawing;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows.Forms;
using Xunit;

namespace IndustrialParkTest;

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
    public void Resolve_WhenPreferredFormIsHidden_UsesItsVisibleOwner() => RunOnSta(() =>
    {
        using var owner = new OffscreenForm();
        using var hidden = new Form { Owner = owner };

        Assert.Same(hidden, ModalOwnerResolver.Resolve(hidden, () => null, () => null));

        owner.Show();

        Assert.Same(owner, ModalOwnerResolver.Resolve(hidden, () => null, () => null));
    });

    private sealed class OffscreenForm : OwnerFocusForm
    {
        public OffscreenForm()
        {
            StartPosition = FormStartPosition.Manual;
            Location = new Point(-20_000, -20_000);
            ShowInTaskbar = false;
        }

        protected override bool ShowWithoutActivation => true;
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
