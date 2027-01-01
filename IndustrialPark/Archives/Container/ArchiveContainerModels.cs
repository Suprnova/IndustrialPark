using System;
using System.Collections.Generic;

namespace IndustrialPark.Archives.Container;

public sealed record ArchivePlatformMetadata
{
    public string PlatformId { get; init; } = "";
    public string PlatformName { get; init; }
    public string Region { get; init; } = "";
    public string Language { get; init; } = "";
    public string GameName { get; init; } = "";

    public Platform? ResolvePlatform()
    {
        if (PlatformId == "XB" || PlatformName == "Xbox" || PlatformId == "BX")
            return Platform.Xbox;
        if (PlatformId == "GC" || PlatformName == "GameCube")
            return Platform.GameCube;
        if (PlatformId == "P2" || PlatformId == "PS2" || PlatformName == "PlayStation 2")
            return Platform.PlayStation2;
        return null;
    }
}

public sealed record ArchivePackageMetadata
{
    public uint SubVersion { get; init; } = 2;
    public ClientVersion ClientVersion { get; init; } = ClientVersion.Default;
    public uint CompatVersion { get; init; } = 1;
    public PackFlags Flags { get; init; } = PackFlags.Default;
    public uint AssetCount { get; init; }
    public uint LayerCount { get; init; }
    public uint MaxAssetSize { get; init; }
    public uint MaxLayerSize { get; init; }
    public uint MaxXFormAssetSize { get; init; }
    public int CreatedDate { get; init; }
    public string CreatedDateString { get; init; } = "";
    public int ModifiedDate { get; init; }
    public ArchivePlatformMetadata Platform { get; init; }
}

public sealed record ArchiveLayerEntry
{
    public LayerType Type { get; init; }
    public List<uint> AssetIds { get; init; } = [];
    public int DebugValue { get; init; } = -1;

    /// <summary>
    /// Whether <see cref="AssetIds"/> is still in the order the archive was opened with, which saving then keeps instead
    /// of sorting by asset type.
    /// </summary>
    public bool KeepsOpenedOrder { get; init; }
}

public sealed record ArchiveHipbMetadata
{
    public const int CurrentVersion = 3;

    public int Version { get; init; } = CurrentVersion;
    public bool VersionMismatch => Version > CurrentVersion;
    public int HasNoLayers { get; init; }
    public Platform? ScoobyPlatform { get; init; }
    public GameVersion? IncrediblesGame { get; init; }
    public Dictionary<int, string> LayerNames { get; init; } = [];

    public string GetLayerName(int index) =>
        LayerNames != null && LayerNames.TryGetValue(index, out string value) ? value : null;
}

public sealed record ArchiveDiagnostic(string Code, string Message, uint? AssetId = null, string FileName = null);

public sealed class ArchiveContainerLoadOptions
{
    public GameVersion? KnownGame { get; init; }
    public Platform? KnownPlatform { get; init; }
    public Func<IReadOnlyList<GameVersion>, GameVersion?> ResolveAmbiguousGame { get; init; }
    public Func<AssetKind, bool> AssetTypeFilter { get; init; }
    public bool LoadAssetPayloads { get; init; } = true;
}
