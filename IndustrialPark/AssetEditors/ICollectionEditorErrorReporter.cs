using IndustrialPark.Other;
using System;
using System.Windows.Forms;

namespace IndustrialPark.AssetEditors;

/// <summary>
/// Injectable service for reporting collection editor validation and commit errors.
/// </summary>
public interface ICollectionEditorErrorReporter
{
    void ReportError(string message);
}

/// <summary>
/// Default WinForms fallback reporter displaying a modal <see cref="MessageBox"/>.
/// </summary>
internal sealed class WinFormsCollectionEditorErrorReporter : ICollectionEditorErrorReporter
{
    private readonly Func<IWin32Window> resolveOwner;
    private readonly Action<IWin32Window, string> showMessage;

    internal static WinFormsCollectionEditorErrorReporter Instance { get; } = new();

    internal WinFormsCollectionEditorErrorReporter(
        Func<IWin32Window> resolveOwner = null,
        Action<IWin32Window, string> showMessage = null)
    {
        this.resolveOwner = resolveOwner ?? (() => ModalOwnerResolver.Resolve());
        this.showMessage = showMessage ?? ((owner, message) => MessageBox.Show(owner, message));
    }

    public void ReportError(string message)
    {
        showMessage(resolveOwner(), message);
    }
}

/// <summary>
/// Routes collection editor errors to a registered <see cref="ICollectionEditorErrorReporter"/>
/// or falls back to <see cref="WinFormsCollectionEditorErrorReporter"/> when no custom editor service is present.
/// </summary>
internal static class CollectionEditorErrorReporter
{
    internal static void Report(IServiceProvider provider, ICollectionEditorService editorService, string errorMessage)
    {
        if (string.IsNullOrEmpty(errorMessage))
            return;

        string fullMessage = "Unable to update collection: " + errorMessage;
        if (provider?.GetService(typeof(ICollectionEditorErrorReporter)) is ICollectionEditorErrorReporter reporter)
        {
            reporter.ReportError(fullMessage);
            return;
        }

        if (editorService == null)
            WinFormsCollectionEditorErrorReporter.Instance.ReportError(fullMessage);
    }
}
