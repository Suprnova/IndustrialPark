using RenderWareFile;
using System;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors;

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
    private readonly Action<IRwAnalyzeWindow> onWindowChanged;
    private IRwAnalyzeWindow currentWindow;

    public RwAnalyzeWindowController(
        Func<RWSection[], IRwAnalyzeWindow> windowFactory = null,
        Action<IRwAnalyzeWindow> onWindowChanged = null)
    {
        this.windowFactory = windowFactory ?? (sections => new RwAnalyzeFormAdapter(sections));
        this.onWindowChanged = onWindowChanged;
    }

    public bool IsOpen => currentWindow != null && !currentWindow.IsDisposed && !currentWindow.Disposing;

    private void SetCurrentWindow(IRwAnalyzeWindow window)
    {
        currentWindow = window;
        onWindowChanged?.Invoke(window);
    }

    public void Open(RWSection[] sections, IWin32Window owner)
    {
        ArgumentNullException.ThrowIfNull(sections);

        Close();
        var window = windowFactory(sections);
        window.FormClosed += OnWindowFormClosed;
        SetCurrentWindow(window);
        window.Show(owner);
    }

    public bool RefreshIfOpen(Func<RWSection[]> getSections)
    {
        if (currentWindow == null)
            return false;

        if (currentWindow.IsDisposed || currentWindow.Disposing)
        {
            currentWindow.FormClosed -= OnWindowFormClosed;
            SetCurrentWindow(null);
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
        SetCurrentWindow(null);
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
            SetCurrentWindow(null);
        }
        else if (sender is IRwAnalyzeWindow closedWindow)
        {
            closedWindow.FormClosed -= OnWindowFormClosed;
        }
    }
}
