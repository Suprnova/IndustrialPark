using System;
using System.Windows.Forms;

namespace IndustrialPark.Assets;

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
    internal static WinFormsCollectionEditorErrorReporter Instance { get; } = new();

    public void ReportError(string message)
    {
        MessageBox.Show(message);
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
