using IndustrialPark.Archives.Container;
using System;
using System.Collections.Generic;
using IndustrialPark.ArchiveEditors.Other;

namespace IndustrialPark.Archives;

public sealed class ArchiveOpenOptions
{
    public bool Subscriptions { get; init; } = false;
    public bool PreDecodeTextures { get; init; } = false;
    public IArchiveHost Host { get; init; }
    public GameVersion? KnownGame { get; init; } = null;
    public Platform? KnownPlatform { get; init; } = null;
    public Func<IReadOnlyList<GameVersion>, GameVersion?> ResolveUnknownGame { get; init; }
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
    public PreDecodedTextureBatch PreDecodedTextures { get; init; }
}

public sealed record AssetManifestEntry(uint AssetID, AssetKind AssetType);

public sealed class ArchiveLoadContext
{
    internal ArchiveContainer Container { get; }
    internal string FilePath { get; }
    internal bool Subscriptions { get; }
    internal IProgressBar ProgressBar { get; }
    internal IArchiveHost Host { get; }

    internal ArchiveLoadContext(ArchiveContainer container, string filePath, bool subscriptions, IProgressBar progressBar, IArchiveHost host = null)
    {
        Container = container;
        FilePath = filePath;
        Subscriptions = subscriptions;
        ProgressBar = progressBar;
        Host = host;
    }
}
