using RenderWareFile;
using System;
using System.Windows.Forms;
using IndustrialPark.Other;
using IndustrialPark.MainWindow;

namespace IndustrialPark.AssetEditors;

internal interface IRwAnalyzeWindow
{
    bool IsDisposed { get; }
    bool Disposing { get; }
    event FormClosedEventHandler FormClosed;
    bool MatchesSender(object sender) => ReferenceEquals(this, sender);
    void SetData(RWSection[] sections);
    void Show(IWin32Window owner);
    void Close();
    void Dispose();
}

internal sealed class RwAnalyzeFormAdapter : IRwAnalyzeWindow
{
    private readonly RWAnalyze form;

    public RwAnalyzeFormAdapter(RWSection[] sections)
    {
        form = new RWAnalyze(sections);
    }

    public RWAnalyze Form => form;
    public bool IsDisposed => form.IsDisposed;
    public bool Disposing => form.Disposing;

    public event FormClosedEventHandler FormClosed
    {
        add => form.FormClosed += value;
        remove => form.FormClosed -= value;
    }

    public bool MatchesSender(object sender) => ReferenceEquals(this, sender) || ReferenceEquals(form, sender);
    public void SetData(RWSection[] sections) => form.SetData(sections);
    public void Show(IWin32Window owner) => form.Show(owner);
    public void Close() => form.Close();
    public void Dispose() => form.Dispose();
}

internal sealed class RwAnalyzeWindowController
{
    private readonly Func<RWSection[], IRwAnalyzeWindow> windowFactory;
    private IRwAnalyzeWindow currentWindow;

    public RwAnalyzeWindowController(Func<RWSection[], IRwAnalyzeWindow> windowFactory = null)
    {
        this.windowFactory = windowFactory ?? (sections => new RwAnalyzeFormAdapter(sections));
    }

    public bool IsOpen => currentWindow != null && !currentWindow.IsDisposed && !currentWindow.Disposing;
    public IRwAnalyzeWindow CurrentWindow => currentWindow;
    public RWAnalyze CurrentForm => (currentWindow as RwAnalyzeFormAdapter)?.Form;

    internal static bool IsValidOwner(IWin32Window owner)
    {
        if (owner == null)
            return true;

        if (owner is MainForm mainForm)
            return AssetEditorLifecycleHelper.IsMainFormLive(mainForm);

        return ModalOwnerResolver.IsLiveOwner(owner);
    }

    public void Open(RWSection[] sections, IWin32Window owner)
    {
        ArgumentNullException.ThrowIfNull(sections);

        if (!IsValidOwner(owner))
            return;

        Close();
        var window = windowFactory(sections);
        AssetEditorLifecycleHelper.OpenWithRollback(
            window,
            dockAndShow: w =>
            {
                w.FormClosed += OnWindowFormClosed;
                currentWindow = w;
                w.Show(owner);
            },
            register: _ => { },
            cleanupOnFailure: w =>
            {
                w.FormClosed -= OnWindowFormClosed;
                if (ReferenceEquals(currentWindow, w))
                    currentWindow = null;
            },
            isDisposed: w => w.IsDisposed,
            disposeEditor: w => w.Dispose());
    }

    public bool RefreshIfOpen(Func<RWSection[]> getSections)
    {
        if (currentWindow == null)
            return false;

        if (currentWindow.IsDisposed || currentWindow.Disposing)
        {
            currentWindow.FormClosed -= OnWindowFormClosed;
            currentWindow = null;
            return false;
        }

        try
        {
            currentWindow.SetData(getSections());
            return true;
        }
        catch
        {
            Close();
            return false;
        }
    }

    public void Close()
    {
        var window = currentWindow;
        currentWindow = null;
        if (window == null)
            return;

        window.FormClosed -= OnWindowFormClosed;
        if (!window.IsDisposed && !window.Disposing)
        {
            window.Close();
            if (!window.IsDisposed)
                window.Dispose();
        }
    }

    private void OnWindowFormClosed(object sender, FormClosedEventArgs e)
    {
        var window = currentWindow;
        if (window != null && (window.MatchesSender(sender) || window.IsDisposed || window.Disposing))
        {
            window.FormClosed -= OnWindowFormClosed;
            currentWindow = null;
        }
        else if (sender is IRwAnalyzeWindow closedWindow)
        {
            closedWindow.FormClosed -= OnWindowFormClosed;
        }
    }
}
