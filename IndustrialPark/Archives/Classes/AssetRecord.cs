using HipHopFile;

namespace IndustrialPark.Archives;

public sealed record AssetRecord
{
    public uint AssetID { get; init; }
    public AssetType AssetType { get; init; }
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
        AssetType assetType,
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
        AssetType = assetType;
        Flags = flags;
        AssetFileName = assetFileName ?? "";
        Checksum = checksum;
        CustomAssetTypeCode = customAssetTypeCode;
        Data = data ?? [];
        Game = game;
        Platform = platform;
    }
}
