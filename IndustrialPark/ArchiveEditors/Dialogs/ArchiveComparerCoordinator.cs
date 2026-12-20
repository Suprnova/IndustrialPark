using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace IndustrialPark.ArchiveEditors;

public enum ArchiveComparerCloseAction
{
    AllowClose,
    CancelOperationAndDeferClose,
    CancelOperationAndAllowClose
}

public readonly record struct ArchiveComparerSelectionDefaults(
    int SourceIndex,
    int DestinationIndex,
    bool ActionsEnabled);

public readonly record struct ArchiveComparerValidationResult(
    bool IsValid,
    string WarningMessage);

public readonly record struct DeltaSaveDialogDefaults(
    string DefaultExtension,
    string FileName);

public static class ArchiveComparerCoordinator
{
    public static ArchiveComparerCloseAction EvaluateCloseAction(bool isOperationRunning, CloseReason closeReason)
    {
        if (!isOperationRunning)
            return ArchiveComparerCloseAction.AllowClose;

        if (closeReason == CloseReason.UserClosing)
            return ArchiveComparerCloseAction.CancelOperationAndDeferClose;

        return ArchiveComparerCloseAction.CancelOperationAndAllowClose;
    }

    public static ArchiveComparerSelectionDefaults ComputeSelectionDefaults(int archiveCount)
    {
        if (archiveCount <= 0)
            return new ArchiveComparerSelectionDefaults(-1, -1, false);

        if (archiveCount == 1)
            return new ArchiveComparerSelectionDefaults(0, 0, false);

        return new ArchiveComparerSelectionDefaults(0, 1, true);
    }

    public static ArchiveComparerValidationResult ValidateSelection(object source, object destination)
    {
        if (source == null || destination == null)
            return new ArchiveComparerValidationResult(false, "Select both a source archive and a destination archive.");

        if (ReferenceEquals(source, destination))
            return new ArchiveComparerValidationResult(false, "The source and destination archives must be different.");

        return new ArchiveComparerValidationResult(true, null);
    }

    public static DeltaSaveDialogDefaults BuildDeltaSaveDefaults(string currentFilePath, string levelName)
    {
        string defaultExt = string.IsNullOrEmpty(currentFilePath)
            ? string.Empty
            : Path.GetExtension(currentFilePath).Trim('.');
        string safeLevelName = string.IsNullOrEmpty(levelName) ? "archive" : levelName;
        return new DeltaSaveDialogDefaults(defaultExt, $"{safeLevelName}_delta");
    }

    public const string ClosedArchiveLabel = "[Closed]";

    public static string FormatArchiveLabel(string levelName, string currentFilePath) =>
        $"[{levelName}] {currentFilePath ?? ""}";

    public static string FormatArchiveLabel(Archive archive) =>
        archive == null
            ? ClosedArchiveLabel
            : FormatArchiveLabel(archive.LevelName, archive.CurrentFilePath);

    public static string FormatAsset(Asset asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        return $"{asset.assetID:X8} [{asset.assetType}] {asset.assetName}";
    }

    public static string FormatAsset(AssetHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        return $"{host.AssetID:X8} [{host.AssetType}] {host.AssetName}";
    }

    public static string FormatAsset(AssetRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        return $"{record.AssetID:X8} [{record.AssetType}] {record.AssetName}";
    }

    public static string BuildReport(ArchiveComparisonResult comparison)
    {
        ArgumentNullException.ThrowIfNull(comparison);

        var report = new StringBuilder();
        AppendAssetSection(report, "Assets present in source but not destination", comparison.AssetsOnlyInSource,
            entry => FormatEntry(entry.SourceHost, entry.SourceAsset, entry.SourceRecord));
        AppendAssetSection(report, "Assets present in destination but not source", comparison.AssetsOnlyInDestination,
            entry => FormatEntry(entry.DestinationHost, entry.DestinationAsset, entry.DestinationRecord));
        AppendAssetSection(report, "Assets present in both with modified data", comparison.ModifiedAssets,
            entry => FormatEntry(entry.SourceHost, entry.SourceAsset, entry.SourceRecord));
        AppendAssetSection(report, "Assets present in both with identical data", comparison.IdenticalAssets,
            entry => FormatEntry(entry.SourceHost, entry.SourceAsset, entry.SourceRecord));
        return report.ToString();
    }

    private static string FormatEntry(AssetHost host, Asset legacyAsset, AssetRecord record)
    {
        if (record != null)
            return FormatAsset(record);
        if (host != null)
            return FormatAsset(host);
        return FormatAsset(legacyAsset);
    }

    private static void AppendAssetSection(
        StringBuilder report,
        string title,
        IEnumerable<ArchiveAssetComparison> assets,
        Func<ArchiveAssetComparison, string> format)
    {
        var entries = assets.ToArray();
        report.AppendLine($"{title} ({entries.Length})");
        report.AppendLine(new string('-', title.Length + entries.Length.ToString().Length + 3));
        foreach (var entry in entries)
            report.AppendLine(format(entry));
        report.AppendLine();
    }
}
