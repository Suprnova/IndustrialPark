using EvilHop.Serialization;
using IndustrialPark.Archives.Container;
using System;
using System.Collections.Generic;

namespace IndustrialPark.Archives;

public sealed class ArchiveSaveSnapshot
{
    public ArchiveContainer Container { get; }
    public string TargetPath { get; }
    public bool CreateBackup { get; }
    public bool IncludeHipb { get; }

    public ArchiveSaveSnapshot(
        ArchiveContainer container,
        string targetPath,
        bool createBackup,
        bool includeHipb)
    {
        Container = container ?? throw new ArgumentNullException(nameof(container));
        TargetPath = targetPath ?? throw new ArgumentNullException(nameof(targetPath));
        CreateBackup = createBackup;
        IncludeHipb = includeHipb;
    }
}

public sealed record ArchiveReportAssetEntry(uint AssetID, string AssetName, bool IsInvisible);

public sealed record ArchiveReportLayerSnapshot(
    string LayerDisplay,
    IReadOnlyList<AssetKind> AssetTypes,
    IReadOnlyList<ArchiveReportAssetEntry> Assets);

public sealed record ArchiveReportLinkEntry(
    ushort SendEventId,
    ushort ReceiveEventId,
    string TargetAssetName);

public sealed record ArchiveReportAssetLinksSnapshot(
    string AssetName,
    IReadOnlyList<ArchiveReportLinkEntry> Links);

public sealed class ArchiveReportSnapshot
{
    public string CurrentFilePath { get; init; }
    public Platform Platform { get; init; }
    public GameVersion Game { get; init; }
    public int LayerCount { get; init; }
    public int AssetCount { get; init; }
    public bool UnsavedChanges { get; init; }
    public string EnvironmentName { get; init; }
    public IReadOnlyDictionary<AssetType, int> TypeTotals { get; init; }
    public IReadOnlyList<ArchiveReportLayerSnapshot> Layers { get; init; }
    public IReadOnlyList<ArchiveReportAssetLinksSnapshot> AssetLinks { get; init; }
    public int TotalModels { get; init; }
    public IReadOnlyList<(uint AssetID, string AssetName)> UnusedModels { get; init; }
    public IReadOnlyList<(uint AssetID, string AssetName)> ModelCandidates { get; init; }
    public IReadOnlyList<AssetHost> WorkspaceHosts { get; init; }
}

public enum VerificationEntryKind
{
    Record,
    Texture,
    RenderWareModel,
    NoOpPayload,
    EvilHop
}

public sealed class ArchiveVerificationEntry
{
    public VerificationEntryKind Kind { get; init; }
    public uint AssetID { get; init; }
    public AssetType AssetType { get; init; }
    public string AssetName { get; init; }
    public AssetRecord Record { get; init; }
    public bool HasValidSections { get; init; }
    public IReadOnlyList<string> ModelTextures { get; init; }
    public IReadOnlyList<string> Diagnostics { get; init; }
    public string FailureMessage { get; init; }
    public EvilHop.Assets.Asset EvilHopAsset { get; init; }
}

public sealed class ArchiveVerificationSnapshot
{
    public GameVersion Game { get; init; }
    public Platform Platform { get; init; }
    public FormatProfile FormatProfile { get; init; }
    public IReadOnlyList<ArchiveVerificationEntry> OrderedEntries { get; init; }
    public IReadOnlyList<AssetRecord> OrderedRecords { get; init; }
    public IReadOnlySet<uint> KnownAssetIds { get; init; }
    public IReadOnlyDictionary<uint, string> KnownAssetNames { get; init; }
    public IReadOnlySet<uint> ReferencedAssetIds { get; init; }
    public IReadOnlyList<AssetHost> WorkspaceHosts { get; init; }
    internal bool EntriesRequireSorting { get; init; }
    public IReadOnlyDictionary<int, IReadOnlyList<string>> PreCapturedErrorsByRecordIndex { get; init; }
}
