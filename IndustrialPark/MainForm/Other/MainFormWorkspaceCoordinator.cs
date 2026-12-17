using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace IndustrialPark;

internal readonly record struct ArchiveTitleEntry(string FileName, bool HasUnsavedChanges);

internal readonly record struct AssetVisibilityMenuEntry(AssetKind Kind, string Label, bool IsVisible);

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
}
