using RenderWareFile;
using RenderWareFile.Sections;
using System.IO;

namespace IndustrialPark.Archives;

public static class RenderWareTextureVersionHelper
{
    public static RWVersion GetTextureVersion(GameVersion game, Platform platform)
    {
        switch (game)
        {
            case GameVersion.N100F when platform == Platform.PlayStation2:
                return (3, 1, 0, 0);
            case GameVersion.N100F when platform == Platform.GameCube:
                return (3, 3, 0, 2);
            case GameVersion.BFBB when platform == Platform.GameCube:
                return (3, 4, 0, 3);
            case GameVersion.N100F when platform == Platform.Xbox:
                return (3, 4, 0, 5);
            case GameVersion.BFBB:
            case GameVersion.Incredibles when platform == Platform.PlayStation2:
            case GameVersion.TSSM when platform == Platform.PlayStation2:
                return (3, 5, 0, 0);
            default:
                return (3, 7, 0, 2, 0xA);
        }
    }

    public static string GetTargetPlatformName(Platform platform) =>
        platform == Platform.GameCube ? "Gamecube" :
        platform == Platform.Xbox ? "XBOX" :
        platform == Platform.PlayStation2 ? "PS2" : "PC";

    public static void ExportSingleTextureToRwtex(TextureNative_0015 texture, string fileName) =>
        File.WriteAllBytes(fileName, texture.GetBytes(texture.renderWareVersion));

    public static void FixTextureForScooby(ref byte[] data)
    {
        for (int j = 0x6D; j < 0x8C; j++)
            data[j] = 0xCD;
    }
}
