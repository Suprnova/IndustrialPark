using System;

namespace IndustrialPark.ArchiveEditors.Other;

internal readonly record struct ArchiveEditorMetadataResetPlan(
    string Title,
    bool UnsavedChanges,
    string FileSizeStatusText);

internal sealed class ArchiveEditorMetadataResetContext
{
    public bool IsUiDisposed { get; init; }
    public Action<string> SetTitle { get; init; }
    public Action<string> SetMainFormToolStripItemName { get; init; }
    public Action<bool> SetUnsavedChanges { get; init; }
    public Action UpdateFilePathStatus { get; init; }
    public Action<string> SetFileSizeStatus { get; init; }
    public Action RefreshToolbarState { get; init; }
    public Action RefreshVisibilityButtons { get; init; }
}

internal sealed class ArchiveEditorEmptyStateResetContext
{
    public bool IsUiDisposed { get; init; }
    public Action CancelPendingSelectionUpdate { get; init; }
    public Action<Action> RunInUiMutation { get; init; }
    public Action ClearAssetList { get; init; }
    public Action ClearLayerControls { get; init; }
    public Action ClearAssetTypeFilter { get; init; }
    public Action ClearSelection { get; init; }
    public Action ClearSearchState { get; init; }
    public Action<string> SetSelectionCountStatus { get; init; }
    public Action ClearTargetFocus { get; init; }
    public Action DisableMenuItems { get; init; }
    public ArchiveEditorMetadataResetContext MetadataReset { get; init; }
}

internal static class ArchiveEditorEmptyStateCoordinator
{
    internal const string DefaultEditorTitle = "Archive Editor";

    internal static ArchiveEditorMetadataResetPlan CreateDefaultMetadataReset() =>
        new(
            Title: DefaultEditorTitle,
            UnsavedChanges: false,
            FileSizeStatusText: string.Empty);

    internal static bool ApplyMetadataReset(ArchiveEditorMetadataResetContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.IsUiDisposed)
            return false;

        ArchiveEditorMetadataResetPlan plan = CreateDefaultMetadataReset();
        context.SetTitle?.Invoke(plan.Title);
        context.SetMainFormToolStripItemName?.Invoke(plan.Title);
        context.SetUnsavedChanges?.Invoke(plan.UnsavedChanges);
        context.UpdateFilePathStatus?.Invoke();
        context.SetFileSizeStatus?.Invoke(plan.FileSizeStatusText);
        context.RefreshToolbarState?.Invoke();
        context.RefreshVisibilityButtons?.Invoke();
        return true;
    }

    internal static bool ResetToEmptyState(ArchiveEditorEmptyStateResetContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.IsUiDisposed)
            return false;

        context.CancelPendingSelectionUpdate?.Invoke();

        void ClearControls()
        {
            context.ClearAssetList?.Invoke();
            context.ClearLayerControls?.Invoke();
            context.ClearAssetTypeFilter?.Invoke();
            context.ClearSelection?.Invoke();
            context.ClearSearchState?.Invoke();
            context.SetSelectionCountStatus?.Invoke(
                ArchiveEditorMenuStateCoordinator.FormatSelectionCountLabel(0, 0));
        }

        if (context.RunInUiMutation != null)
            context.RunInUiMutation(ClearControls);
        else
            ClearControls();

        context.ClearTargetFocus?.Invoke();
        context.DisableMenuItems?.Invoke();

        if (context.MetadataReset != null)
            ApplyMetadataReset(context.MetadataReset);

        return true;
    }
}
