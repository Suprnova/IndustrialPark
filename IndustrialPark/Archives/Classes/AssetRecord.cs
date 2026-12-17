using System;
using System.IO;
using System.Linq;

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
    public AssetFlags Flags { get; init; }
    public string AssetName { get; init; } = "";
    public string AssetFileName { get; init; } = "";
    public int Checksum { get; init; }
    public string CustomAssetTypeCode { get; init; }
    public byte[] Data { get; init; } = [];
    public GameVersion? Game { get; init; }
    public Platform? Platform { get; init; }
    public int Alignment { get; init; }
    public int FileOffset { get; init; }
    public int FileSize { get; init; }
    public int PlusValue { get; init; }

    public AssetRecord()
    {
    }

    public AssetRecord(
        string assetName,
        AssetKind assetKind,
        AssetFlags flags,
        byte[] data,
        GameVersion? game,
        Platform? platform,
        string assetFileName = "",
        int checksum = 0,
        string customAssetTypeCode = null,
        int alignment = 0)
    {
        AssetName = assetName ?? "";
        AssetID = BKDRHash(AssetName);
        AssetKind = assetKind;
        Flags = flags;
        AssetFileName = assetFileName ?? "";
        Checksum = checksum;
        CustomAssetTypeCode = customAssetTypeCode;
        Data = data ?? [];
        Game = game;
        Platform = platform;
        Alignment = alignment;
        FileSize = Data.Length;
    }

    public static uint BKDRHash(string str)
    {
        str = (str ?? "").ToUpper();
        const uint seed = 131;
        uint hash = 0;
        for (int i = 0; i < str.Length; i++)
            hash = (hash * seed) + str[i];
        return hash;
    }

    public string GetAssetTypeCode()
    {
        string code = !string.IsNullOrEmpty(CustomAssetTypeCode)
            ? CustomAssetTypeCode
            : AssetType.GetCode();
        if (string.IsNullOrEmpty(code) || code.Length > 4 || code.Any(c => c > byte.MaxValue))
            throw new InvalidDataException("Asset type code must contain between 1 and 4 single-byte characters.");
        return code.PadRight(4, ' ');
    }
}
