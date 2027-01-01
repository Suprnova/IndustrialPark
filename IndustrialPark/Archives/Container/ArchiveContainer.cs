using EvilHop.Serialization;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace IndustrialPark.Archives.Container;

public class ArchiveContainer
{
    public ArchivePackageMetadata Package { get; set; }
    public List<AssetRecord> Assets { get; set; }
    public List<ArchiveLayerEntry> Layers { get; set; }
    public int AssetTableInf { get; set; }
    public int LayerTableInf { get; set; }
    public ArchiveHipbMetadata Hipb { get; set; }
    public IReadOnlyList<ArchiveDiagnostic> Diagnostics { get; set; } = [];
    public EvilHop.Archive EvilHopArchive { get; set; }
    public FormatProfile FormatProfile
    {
        get;
        set
        {
            if (field != value)
            {
                ClearPreDecodedEvilHopAssets();
                DetectedFormatProfile = null;
            }
            field = value;
        }
    }

    internal FormatProfile DetectedFormatProfile { get; set; }

    /// <summary>
    /// The offset the opened archive lists for each asset without data, or <see langword="null"/> to place them like any
    /// other asset.
    /// </summary>
    /// <remarks>
    /// Shipped archives often list these at 0. A save that starts from <see cref="EvilHopArchive"/> keeps them by itself.
    /// </remarks>
    internal IReadOnlyDictionary<uint, uint> EmptyAssetOffsets { get; set; }
    internal IReadOnlyList<AssetHost> AssetHosts { get; set; }
    internal Dictionary<uint, EvilHop.Assets.Asset> PreDecodedEvilHopAssets { get; private set; }
    internal FormatProfile PreDecodedEvilHopProfile { get; private set; }

    internal void SetPreDecodedEvilHopAssets(Dictionary<uint, EvilHop.Assets.Asset> assets, FormatProfile profile)
    {
        if (assets is { Count: > 0 } && profile != null && profile == FormatProfile)
        {
            PreDecodedEvilHopAssets = assets;
            PreDecodedEvilHopProfile = profile;
        }
        else
        {
            ClearPreDecodedEvilHopAssets();
        }
    }

    internal bool TryTakePreDecodedEvilHopAsset(uint assetId, FormatProfile expectedProfile, out EvilHop.Assets.Asset asset)
    {
        if (PreDecodedEvilHopAssets != null
            && expectedProfile != null
            && PreDecodedEvilHopProfile == expectedProfile
            && PreDecodedEvilHopAssets.Remove(assetId, out asset))
        {
            if (PreDecodedEvilHopAssets.Count == 0)
                ClearPreDecodedEvilHopAssets();
            return true;
        }

        asset = null;
        return false;
    }

    internal void ClearPreDecodedEvilHopAssets()
    {
        PreDecodedEvilHopAssets = null;
        PreDecodedEvilHopProfile = null;
    }

    public GameVersion? Game
    {
        get;
        set
        {
            if (field != value)
            {
                ClearPreDecodedEvilHopAssets();
                DetectedFormatProfile = null;
            }
            field = value;
            if (FormatProfile != null && value.HasValue && FormatProfile.Game != value.Value)
                FormatProfile = null;

            if (Assets == null)
                return;

            for (int i = 0; i < Assets.Count; i++)
            {
                if (Assets[i].Game != value)
                    Assets[i] = Assets[i] with { Game = value };
            }
        }
    }

    public Platform? Platform
    {
        get;
        set
        {
            var previous = field;
            if (previous != value)
            {
                ClearPreDecodedEvilHopAssets();
                DetectedFormatProfile = null;
            }
            field = value;
            if (FormatProfile != null && FormatProfile.Platform != value)
                FormatProfile = FormatProfile with { Platform = value };

            if (Assets == null)
                return;

            for (int i = 0; i < Assets.Count; i++)
            {
                var record = Assets[i];
                var updatedKind = record.AssetKind;
                if (previous is null
                    && value.HasValue
                    && record.AssetKind.IsDynamic
                    && record.Data is { Length: >= 12 }
                    && (record.Platform != value || !record.AssetKind.DynamicKind.HasValue))
                {
                    var dynaKind = ResolveDynamicKind(record.Data, value);
                    updatedKind = new AssetKind(AssetType.Dynamic, dynaKind);
                }

                if (record.Platform != value || updatedKind != record.AssetKind)
                {
                    Assets[i] = record with
                    {
                        Platform = value,
                        AssetKind = updatedKind
                    };
                }
            }
        }
    }

    public ArchiveContainer(
        GameVersion? game,
        Platform? platform,
        ArchivePackageMetadata package,
        List<AssetRecord> assets,
        List<ArchiveLayerEntry> layers,
        ArchiveHipbMetadata hipb = null,
        int assetTableInf = 0,
        int layerTableInf = 0,
        IReadOnlyList<ArchiveDiagnostic> diagnostics = null,
        EvilHop.Archive evilHopArchive = null,
        FormatProfile formatProfile = null)
    {
        Package = package ?? new ArchivePackageMetadata();
        Assets = assets ?? [];
        Layers = layers ?? [];
        AssetTableInf = assetTableInf;
        LayerTableInf = layerTableInf;
        Hipb = hipb ?? new ArchiveHipbMetadata();
        Diagnostics = diagnostics ?? [];
        EvilHopArchive = evilHopArchive;
        FormatProfile = formatProfile ?? evilHopArchive?.Serializer?.Profile;
        Game = game;
        Platform = platform;
    }

    internal static DynamicKind? ResolveDynamicKind(byte[] data, Platform? platform) =>
        data == null ? null : ResolveDynamicKind(data.AsSpan(), platform);

    internal static DynamicKind? ResolveDynamicKind(ReadOnlySpan<byte> data, Platform? platform)
    {
        if (data.Length < 12)
            return null;

        uint hash = platform == EvilHop.Common.Platform.GameCube
            ? BinaryPrimitives.ReadUInt32BigEndian(data.Slice(8, 4))
            : BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(8, 4));
        return (DynamicKind)hash;
    }
}
