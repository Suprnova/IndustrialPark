using HipHopFile;
using System;
using System.Collections.Generic;

namespace IndustrialPark.Archives;

public sealed class ArchiveOpenOptions
{
    public bool Subscriptions { get; init; } = false;
    public GameVersion? KnownGame { get; init; } = null;
    public Platform? KnownPlatform { get; init; } = null;
    public Func<GameVersion?> ResolveUnknownGame { get; init; }
    public Func<Platform?> ResolveUnknownPlatform { get; init; }
    public Func<AssetKind, bool> AssetTypeFilter { get; init; }
    public Action<GameVersion?, Platform?> ValidateMetadata { get; init; }
    public IProgressBar ProgressBar { get; init; }
    public Action<int> OnAssetCountKnown { get; init; }
}

public sealed record ArchiveVersionMismatch(int ExpectedVersion, int ActualVersion);

public sealed class ArchiveOpenResult
{
    public Archive Archive { get; init; }
    public List<AssetError> Errors { get; init; } = [];
    public ArchiveVersionMismatch VersionMismatchWarning { get; init; }
    public IReadOnlyDictionary<uint, byte[]> InitialAssetBytes { get; init; }
    public IReadOnlyDictionary<uint, AssetKind> AssetTypes { get; init; }
}

public sealed record AssetManifestEntry(uint AssetID, AssetKind AssetType);

public sealed class ArchiveLoadContext
{
    internal HipFile HipFile { get; }
    internal string FilePath { get; }
    internal bool Subscriptions { get; }
    internal IProgressBar ProgressBar { get; }

    internal ArchiveLoadContext(HipFile hipFile, string filePath, bool subscriptions, IProgressBar progressBar)
    {
        HipFile = hipFile;
        FilePath = filePath;
        Subscriptions = subscriptions;
        ProgressBar = progressBar;
    }
}
