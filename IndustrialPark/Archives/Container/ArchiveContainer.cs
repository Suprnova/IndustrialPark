using HipHopFile;
using IndustrialPark.Archives.Mappers;
using System;
using HipAssetType = HipHopFile.AssetType;
using HipPlatform = HipHopFile.Platform;

namespace IndustrialPark.Archives.Container;

public class ArchiveContainer
{
    public Section_PACK PACK { get; set; }
    public Section_DICT DICT { get; set; }
    public Section_HIPB HIPB { get; set; }

    public GameVersion? Game
    {
        get;
        set
        {
            field = value;
            var hipGame = HipHopFileEnumMapper.ToHipHop(value);
            foreach (var ahdr in DICT?.ATOC?.AHDRList ?? [])
                ahdr.Game = hipGame;
        }
    }

    public HipPlatform Platform
    {
        get;
        set
        {
            var previous = field;
            field = value;
            foreach (var ahdr in DICT?.ATOC?.AHDRList ?? [])
            {
                ahdr.Platform = value;
                if (previous == HipPlatform.Unknown && value != HipPlatform.Unknown && ahdr.IsDyna && ahdr.data is { Length: >= 12 })
                    ahdr.assetType = ResolveDynaAssetType(ahdr.data, value);
            }
        }
    }

    public ArchiveContainer(GameVersion? game, HipPlatform platform, Section_PACK pack, Section_DICT dict, Section_HIPB hipb)
    {
        PACK = pack;
        DICT = dict;
        HIPB = hipb;
        Game = game;
        Platform = platform;
    }

    internal static HipAssetType ResolveDynaAssetType(byte[] data, HipPlatform platform)
    {
        if (data == null || data.Length < 12)
            return HipAssetType.CustomDyna;

        uint hash = platform == HipPlatform.GameCube
            ? BitConverter.ToUInt32([data[0xB], data[0xA], data[0x9], data[0x8]], 0)
            : BitConverter.ToUInt32(data, 8);
        return ((DynaType)hash).ToAssetType();
    }
}
