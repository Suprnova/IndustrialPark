using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace IndustrialPark.MainWindow.Other;

internal readonly record struct ArchiveTitleEntry(string FileName, bool HasUnsavedChanges);

internal readonly record struct AssetVisibilityMenuEntry(AssetKind Kind, string Label, bool IsVisible);

internal enum AssetVisibilityMenuDiffKind
{
    Unchanged,
    UpdateVisibilityOnly,
    Rebuild,
}

internal enum BulkAssetVisibilityAction
{
    EnableAll,
    DisableAll,
    EnableUiMode,
    DisableUiMode,
    UnhideAll,
}

internal readonly record struct AssetVisibilityChange(AssetKind Kind, bool IsVisible);

internal readonly record struct BulkAssetVisibilityPlan(
    IReadOnlyList<AssetVisibilityChange> Changes,
    bool ReopenDropDowns);

internal readonly record struct UserTemplateSelectionState(
    int SelectedIndex,
    AssetTemplate CurrentAssetTemplate,
    string CurrentUserTemplate,
    string StatusLabelText);

internal static class MainFormWorkspaceCoordinator
{
    internal const int MaxRecentArchives = 15;

    internal static string BuildTitleBarText(IEnumerable<ArchiveTitleEntry> archives, string version, bool isDebug)
    {
        ArgumentNullException.ThrowIfNull(archives);

        var archiveList = archives as IList<ArchiveTitleEntry> ?? archives.ToList();
        var builder = new StringBuilder();

        if (archiveList.Count > 0)
        {
            builder.Append('[');
            for (int i = 0; i < archiveList.Count; i++)
            {
                builder.Append(archiveList[i].FileName);
                if (archiveList[i].HasUnsavedChanges)
                    builder.Append('*');
                if (i < archiveList.Count - 1)
                    builder.Append(", ");
            }
            builder.Append("] - ");
        }

        builder.Append("Industrial Park ");
        builder.Append(version);

        if (isDebug)
            builder.Append(" (Debug)");

        return builder.ToString();
    }

    internal static string FormatUiStatusBarText(float cursorX, float cursorY, int fps) =>
        string.Format("Position: [{0:0.0000}, {1:0.0000}] FPS: {2:0.0000}", cursorX, cursorY, fps);

    internal static string FormatCameraStatusBarText(string cameraText, int fps) =>
        $"{cameraText} | FPS: {fps}";

    internal static bool IsLaunchableStageLevelName(string levelName) =>
        levelName is { Length: 4 } && levelName is not ("boot" or "font" or "plat");

    internal static string GetTemplateCaseLabel(TemplateNameCase templateCase) => templateCase switch
    {
        TemplateNameCase.ScreamingSnake => "SCREAMING_SNAKE_01 (default)",
        TemplateNameCase.Snake => "snake_case_01",
        TemplateNameCase.Camel => "camelCase01",
        TemplateNameCase.Pascal => "PascalCase01",
        TemplateNameCase.TitleSnake => "Title_Snake_01",
        _ => throw new ArgumentOutOfRangeException(nameof(templateCase)),
    };

    internal const string NoTemplateStatusText = "Template: None";

    internal static string FormatUserTemplateStatusText(string templateName) =>
        $"Template: {templateName} (User)";

    internal static int GetPreviousTemplateIndex(int currentIndex, int count)
    {
        if (count <= 0)
            return -1;
        return currentIndex <= 0 ? count - 1 : currentIndex - 1;
    }

    internal static int GetNextTemplateIndex(int currentIndex, int count)
    {
        if (count <= 0)
            return -1;
        return currentIndex < 0 || currentIndex >= count - 1 ? 0 : currentIndex + 1;
    }

    internal static UserTemplateSelectionState ReconcileUserTemplateSelection(
        IReadOnlyList<string> templateNames,
        AssetTemplate currentAssetTemplate,
        string currentUserTemplate,
        string currentStatusLabelText)
    {
        if (currentAssetTemplate != AssetTemplate.User_Template)
        {
            return new UserTemplateSelectionState(
                SelectedIndex: -1,
                CurrentAssetTemplate: currentAssetTemplate,
                CurrentUserTemplate: currentUserTemplate ?? string.Empty,
                StatusLabelText: currentStatusLabelText);
        }

        if (templateNames != null && !string.IsNullOrEmpty(currentUserTemplate))
        {
            for (int i = 0; i < templateNames.Count; i++)
            {
                if (string.Equals(templateNames[i], currentUserTemplate, StringComparison.Ordinal))
                {
                    return new UserTemplateSelectionState(
                        SelectedIndex: i,
                        CurrentAssetTemplate: AssetTemplate.User_Template,
                        CurrentUserTemplate: templateNames[i],
                        StatusLabelText: FormatUserTemplateStatusText(templateNames[i]));
                }
            }
        }

        return new UserTemplateSelectionState(
            SelectedIndex: -1,
            CurrentAssetTemplate: AssetTemplate.Null,
            CurrentUserTemplate: string.Empty,
            StatusLabelText: NoTemplateStatusText);
    }

    internal static List<string> UpdateRecentArchivePaths(
        IEnumerable<string> existingPaths,
        string newPath,
        int maxCount = MaxRecentArchives)
    {
        ArgumentNullException.ThrowIfNull(existingPaths);
        if (maxCount < 1)
            throw new ArgumentOutOfRangeException(nameof(maxCount));

        var result = existingPaths.ToList();
        if (!string.IsNullOrEmpty(newPath) && !result.Contains(newPath, StringComparer.Ordinal))
            result.Add(newPath);

        while (result.Count > maxCount)
            result.RemoveAt(0);

        return result;
    }

    internal static IReadOnlyList<AssetVisibilityMenuEntry> BuildVisibilityMenuEntries(
        IEnumerable<AssetKind> assetTypes,
        IAssetVisibilityRegistry visibilityRegistry)
    {
        ArgumentNullException.ThrowIfNull(assetTypes);
        ArgumentNullException.ThrowIfNull(visibilityRegistry);

        var typeSet = assetTypes as HashSet<AssetKind> ?? new HashSet<AssetKind>(assetTypes);
        var names = new Dictionary<AssetKind, string>();

        foreach (var assetType in typeSet)
        {
            if (!visibilityRegistry.Contains(assetType))
                continue;

            var text = AssetTypeContainer.AssetTypeToString(assetType);
            if (assetType == new AssetKind(AssetType.Villain) && typeSet.Contains(AssetType.Duplicator))
                text = $"{AssetTypeContainer.AssetTypeToString(AssetType.Villain)}/{AssetTypeContainer.AssetTypeToString(AssetType.Duplicator)}";

            names.Add(assetType, text);
        }

        return names
            .OrderBy(f => f.Value)
            .Select(kvp => new AssetVisibilityMenuEntry(kvp.Key, kvp.Value, !visibilityRegistry.IsHidden(kvp.Key)))
            .ToList();
    }

    internal static AssetVisibilityMenuDiffKind DiffVisibilityMenuEntries(
        IReadOnlyList<AssetVisibilityMenuEntry> currentEntries,
        IReadOnlyList<AssetVisibilityMenuEntry> nextEntries)
    {
        ArgumentNullException.ThrowIfNull(nextEntries);

        if (currentEntries == null || currentEntries.Count != nextEntries.Count)
            return AssetVisibilityMenuDiffKind.Rebuild;

        bool visibilityChanged = false;
        for (int i = 0; i < nextEntries.Count; i++)
        {
            var current = currentEntries[i];
            var next = nextEntries[i];

            if (current.Kind != next.Kind || !string.Equals(current.Label, next.Label, StringComparison.Ordinal))
                return AssetVisibilityMenuDiffKind.Rebuild;

            if (current.IsVisible != next.IsVisible)
                visibilityChanged = true;
        }

        return visibilityChanged
            ? AssetVisibilityMenuDiffKind.UpdateVisibilityOnly
            : AssetVisibilityMenuDiffKind.Unchanged;
    }

    internal static BulkAssetVisibilityPlan PlanBulkVisibilityUpdate(
        BulkAssetVisibilityAction action,
        IEnumerable<AssetKind> displayedKinds)
    {
        var changes = new List<AssetVisibilityChange>();
        var seen = new HashSet<AssetKind>();

        switch (action)
        {
            case BulkAssetVisibilityAction.EnableAll:
                AddDisplayedKindChanges(displayedKinds, isVisible: true, seen, changes);
                return new BulkAssetVisibilityPlan(changes, ReopenDropDowns: true);

            case BulkAssetVisibilityAction.DisableAll:
                AddDisplayedKindChanges(displayedKinds, isVisible: false, seen, changes);
                return new BulkAssetVisibilityPlan(changes, ReopenDropDowns: true);

            case BulkAssetVisibilityAction.EnableUiMode:
                AddUiModeChanges(displayedKinds, uiVisible: true, seen, changes);
                return new BulkAssetVisibilityPlan(changes, ReopenDropDowns: false);

            case BulkAssetVisibilityAction.DisableUiMode:
                AddUiModeChanges(displayedKinds, uiVisible: false, seen, changes);
                return new BulkAssetVisibilityPlan(changes, ReopenDropDowns: false);

            case BulkAssetVisibilityAction.UnhideAll:
                AddDisplayedKindChanges(displayedKinds, isVisible: true, seen, changes);
                return new BulkAssetVisibilityPlan(changes, ReopenDropDowns: false);

            default:
                throw new ArgumentOutOfRangeException(nameof(action), action, "Unsupported bulk asset visibility action.");
        }
    }

    internal static BulkAssetVisibilityPlan ApplyBulkVisibilityUpdate(
        BulkAssetVisibilityAction action,
        IEnumerable<AssetKind> displayedKinds,
        IAssetVisibilityRegistry visibilityRegistry,
        Action syncMenuCheckStates = null,
        Action updateToolbarVisibilityButtons = null,
        Action showDropDowns = null)
    {
        ArgumentNullException.ThrowIfNull(visibilityRegistry);

        var plan = PlanBulkVisibilityUpdate(action, displayedKinds);

        for (int i = 0; i < plan.Changes.Count; i++)
        {
            var change = plan.Changes[i];
            visibilityRegistry.SetVisible(change.Kind, change.IsVisible);
        }

        syncMenuCheckStates?.Invoke();
        updateToolbarVisibilityButtons?.Invoke();

        if (plan.ReopenDropDowns)
            showDropDowns?.Invoke();

        return plan;
    }

    private static void AddDisplayedKindChanges(
        IEnumerable<AssetKind> displayedKinds,
        bool isVisible,
        HashSet<AssetKind> seen,
        List<AssetVisibilityChange> changes)
    {
        if (displayedKinds == null)
            return;

        foreach (var kind in displayedKinds)
        {
            if (seen.Add(kind))
                changes.Add(new AssetVisibilityChange(kind, isVisible));
        }
    }

    private static void AddUiModeChanges(
        IEnumerable<AssetKind> displayedKinds,
        bool uiVisible,
        HashSet<AssetKind> seen,
        List<AssetVisibilityChange> changes)
    {
        AssetKind uiKind = AssetType.UI;
        AssetKind uiFontKind = AssetType.UIFont;

        if (seen.Add(uiKind))
            changes.Add(new AssetVisibilityChange(uiKind, uiVisible));
        if (seen.Add(uiFontKind))
            changes.Add(new AssetVisibilityChange(uiFontKind, uiVisible));

        if (displayedKinds == null)
            return;

        bool otherVisible = !uiVisible;
        foreach (var kind in displayedKinds)
        {
            if (seen.Add(kind))
                changes.Add(new AssetVisibilityChange(kind, otherVisible));
        }
    }
}
