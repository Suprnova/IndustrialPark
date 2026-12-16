using HipHopFile;

namespace IndustrialPark.Archives;

public sealed record AssetRecord
{
    public uint AssetID { get; init; }
    public AssetKind AssetKind { get; init; }
    public AssetType AssetType
    {
        get => AssetKind.AssetType;
        init => AssetKind = new AssetKind(value, AssetKind.DynamicKind, AssetKind.IsJspInfo);
    }
    public AHDRFlags Flags { get; init; }
    public string AssetName { get; init; } = "";
    public string AssetFileName { get; init; } = "";
    public int Checksum { get; init; }
    public string CustomAssetTypeCode { get; init; }
    public byte[] Data { get; init; } = [];
    public GameVersion Game { get; init; }
    public Platform Platform { get; init; }

    public AssetRecord()
    {
    }

    public AssetRecord(
        string assetName,
        AssetKind assetKind,
        AHDRFlags flags,
        byte[] data,
        GameVersion game,
        Platform platform,
        string assetFileName = "",
        int checksum = 0,
        string customAssetTypeCode = null)
    {
        AssetName = assetName ?? "";
        AssetID = Functions.BKDRHash(AssetName);
        AssetKind = assetKind;
        Flags = flags;
        AssetFileName = assetFileName ?? "";
        Checksum = checksum;
        CustomAssetTypeCode = customAssetTypeCode;
        Data = data ?? [];
        Game = game;
        Platform = platform;
    }
}
