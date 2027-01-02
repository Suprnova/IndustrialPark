namespace IndustrialPark.MainWindow.Other;

internal readonly record struct ViewportContextMenuInput(
    bool CanUndo,
    bool CanRedo,
    bool HasSelectedAssetsInIdleEditor,
    bool HasTargetArchiveEditor,
    bool TargetHasArchive,
    bool TargetIsBusyOrClosing,
    bool TargetAutoLayers,
    int TargetSelectedLayerIndex);

internal readonly record struct ViewportContextMenuState(
    bool UndoEnabled,
    bool RedoEnabled,
    bool HideEnabled,
    bool CopyEnabled,
    bool PasteEnabled,
    bool EditDataEnabled,
    bool RemoveEnabled);

public enum TemplatePlacementDecision
{
    IgnoreRendererNotReady,
    PlaceTemplate,
    IgnoreTargetBusyOrClosing,
    WarnNoTargetArchive,
}

internal static class ViewportContextMenuCoordinator
{
    public static bool CanPasteIntoTarget(
        bool hasTargetArchiveEditor,
        bool targetHasArchive,
        bool targetIsBusyOrClosing,
        bool targetAutoLayers,
        int targetSelectedLayerIndex) =>
        hasTargetArchiveEditor
        && targetHasArchive
        && !targetIsBusyOrClosing
        && (targetAutoLayers || targetSelectedLayerIndex != -1);

    public static ViewportContextMenuState EvaluateContextMenuState(ViewportContextMenuInput input) =>
        new(
            UndoEnabled: input.CanUndo,
            RedoEnabled: input.CanRedo,
            HideEnabled: input.HasSelectedAssetsInIdleEditor,
            CopyEnabled: input.HasSelectedAssetsInIdleEditor,
            PasteEnabled: CanPasteIntoTarget(
                input.HasTargetArchiveEditor,
                input.TargetHasArchive,
                input.TargetIsBusyOrClosing,
                input.TargetAutoLayers,
                input.TargetSelectedLayerIndex),
            EditDataEnabled: input.HasSelectedAssetsInIdleEditor,
            RemoveEnabled: input.HasSelectedAssetsInIdleEditor);

    public static TemplatePlacementDecision EvaluateTemplatePlacement(
        bool isRendererAssetsReady,
        bool hasTargetArchiveEditor,
        bool targetHasArchive,
        bool targetIsBusyOrClosing,
        bool hasBusyOrClosingTargetedArchive)
    {
        if (!isRendererAssetsReady)
            return TemplatePlacementDecision.IgnoreRendererNotReady;

        if (hasTargetArchiveEditor && targetHasArchive && !targetIsBusyOrClosing)
            return TemplatePlacementDecision.PlaceTemplate;

        if (hasBusyOrClosingTargetedArchive)
            return TemplatePlacementDecision.IgnoreTargetBusyOrClosing;

        return TemplatePlacementDecision.WarnNoTargetArchive;
    }
}
