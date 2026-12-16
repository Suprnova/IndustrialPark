using HipHopFile;
using IndustrialPark.Archives.Container;
using System;
using System.Collections.Generic;

namespace IndustrialPark.Archives;

public sealed class ArchiveOpenOptions
{
    public bool Subscriptions { get; init; } = false;
    public Game KnownGame { get; init; } = Game.Unknown;
    public Platform KnownPlatform { get; init; } = Platform.Unknown;
    public Func<Game> ResolveUnknownGame { get; init; }
    public Func<Platform> ResolveUnknownPlatform { get; init; }
    public Func<AssetType, bool> AssetTypeFilter { get; init; }
    public Action<Game, Platform> ValidateMetadata { get; init; }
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
    public IReadOnlyDictionary<uint, AssetType> AssetTypes { get; init; }
}

public sealed record AssetManifestEntry(uint AssetID, AssetType AssetType);

public sealed class ArchiveLoadContext
{
    internal ArchiveContainer Container { get; }
    internal string FilePath { get; }
    internal bool Subscriptions { get; }
    internal IProgressBar ProgressBar { get; }

    internal ArchiveLoadContext(ArchiveContainer container, string filePath, bool subscriptions, IProgressBar progressBar)
    {
        Container = container;
        FilePath = filePath;
        Subscriptions = subscriptions;
        ProgressBar = progressBar;
    }
}
