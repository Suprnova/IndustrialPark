using System;
using System.Threading;
using System.Windows.Forms;

namespace IndustrialPark.Other.Async;

public enum UiMarshalAction
{
    Skip,
    InvokeOnUiThread,
    RunDirect,
}

public static class UiThreadMarshaler
{
    public static UiMarshalAction Evaluate(
        bool isDisposed,
        bool disposing,
        bool isHandleCreated,
        bool invokeRequired,
        bool isCanceled = false,
        bool requireHandleForDirect = false)
    {
        if (isDisposed || disposing || isCanceled)
            return UiMarshalAction.Skip;

        if (invokeRequired)
            return isHandleCreated ? UiMarshalAction.InvokeOnUiThread : UiMarshalAction.Skip;

        if (requireHandleForDirect && !isHandleCreated)
            return UiMarshalAction.Skip;

        return UiMarshalAction.RunDirect;
    }

    public static UiMarshalAction EvaluateDeferred(
        bool isDisposed,
        bool disposing,
        bool isHandleCreated,
        bool isCanceled = false)
    {
        if (isDisposed || disposing || isCanceled || !isHandleCreated)
            return UiMarshalAction.Skip;

        return UiMarshalAction.InvokeOnUiThread;
    }

    public static bool Post(Control control, Action action, CancellationToken cancellationToken = default)
    {
        if (control == null || action == null)
            return false;

        switch (Evaluate(control.IsDisposed, control.Disposing, control.IsHandleCreated, control.InvokeRequired, cancellationToken.IsCancellationRequested))
        {
            case UiMarshalAction.Skip:
                return false;

            case UiMarshalAction.InvokeOnUiThread:
                try
                {
                    control.BeginInvoke(() =>
                    {
                        if (!control.IsDisposed && !control.Disposing && !cancellationToken.IsCancellationRequested)
                            action();
                    });
                    return true;
                }
                catch (ObjectDisposedException)
                {
                    return false;
                }
                catch (InvalidOperationException)
                {
                    return false;
                }

            case UiMarshalAction.RunDirect:
                action();
                return true;

            default:
                return false;
        }
    }

    public static bool PostDeferred(Control control, Action action, CancellationToken cancellationToken = default)
    {
        if (control == null || action == null)
            return false;

        if (EvaluateDeferred(control.IsDisposed, control.Disposing, control.IsHandleCreated, cancellationToken.IsCancellationRequested) != UiMarshalAction.InvokeOnUiThread)
            return false;

        try
        {
            control.BeginInvoke(() =>
            {
                if (!control.IsDisposed && !control.Disposing && !cancellationToken.IsCancellationRequested)
                    action();
            });
            return true;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    public static bool Invoke(Control control, Action action, CancellationToken cancellationToken = default)
    {
        if (control == null || action == null)
            return false;

        switch (Evaluate(control.IsDisposed, control.Disposing, control.IsHandleCreated, control.InvokeRequired, cancellationToken.IsCancellationRequested))
        {
            case UiMarshalAction.Skip:
                return false;

            case UiMarshalAction.InvokeOnUiThread:
                try
                {
                    control.Invoke(() =>
                    {
                        if (!control.IsDisposed && !control.Disposing && !cancellationToken.IsCancellationRequested)
                            action();
                    });
                    return true;
                }
                catch (ObjectDisposedException)
                {
                    return false;
                }
                catch (InvalidOperationException)
                {
                    return false;
                }

            case UiMarshalAction.RunDirect:
                if (control.IsDisposed || control.Disposing || cancellationToken.IsCancellationRequested)
                    return false;

                action();
                return true;

            default:
                return false;
        }
    }

    public static T InvokeOrDefault<T>(
        Control control,
        Func<T> func,
        CancellationToken cancellationToken = default,
        T defaultValue = default)
    {
        if (control == null || func == null)
            return defaultValue;

        switch (Evaluate(control.IsDisposed, control.Disposing, control.IsHandleCreated, control.InvokeRequired, cancellationToken.IsCancellationRequested))
        {
            case UiMarshalAction.Skip:
                return defaultValue;

            case UiMarshalAction.InvokeOnUiThread:
                try
                {
                    return (T)control.Invoke(new Func<T>(() =>
                    {
                        if (control.IsDisposed || control.Disposing || cancellationToken.IsCancellationRequested)
                            return defaultValue;

                        return func();
                    }));
                }
                catch (ObjectDisposedException)
                {
                    return defaultValue;
                }
                catch (InvalidOperationException)
                {
                    return defaultValue;
                }

            case UiMarshalAction.RunDirect:
                if (control.IsDisposed || control.Disposing || cancellationToken.IsCancellationRequested)
                    return defaultValue;

                return func();

            default:
                return defaultValue;
        }
    }
}
