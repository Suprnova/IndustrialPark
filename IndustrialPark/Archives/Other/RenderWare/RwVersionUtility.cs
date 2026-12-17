using RenderWareFile;

namespace IndustrialPark.Archives;

public static class RwVersionUtility
{
    /// <summary>
    /// Checks for a RenderWare version mismatch. Assumes platform is the same since we only change the version, not converting the binary.
    /// </summary>
    public static bool IsVersionMismatch(Platform platform, GameVersion game, AssetType type, RWVersion? ver)
    {
        if (ver == null || ver == RWVersion.Undefined)
            return false;

        if (type == AssetType.Texture || type == AssetType.StreamingTexture)
        {
            return platform switch
            {
                Platform.GameCube when game >= GameVersion.Incredibles && ver < (3, 5) => true,
                Platform.GameCube when game == GameVersion.BFBB && !ver.Value.InRange((3, 4, 0, 3), (3, 5)) => true,
                Platform.GameCube when game == GameVersion.N100F && ver != (3, 3, 0, 2) => true,
                Platform.PlayStation2 when game == GameVersion.N100F && ver != (3, 1) => true,
                Platform.PlayStation2 when game == GameVersion.ROTU && ver < (3, 7, 0, 2) => true,
                Platform.PlayStation2 when game >= GameVersion.BFBB && game < GameVersion.ROTU && ver != (3, 5) => true,
                Platform.Xbox when game == GameVersion.N100F && ver != (3, 4, 0, 5) => true,
                Platform.Xbox when game == GameVersion.BFBB && ver != (3, 5) => true,
                Platform.Xbox when game >= GameVersion.Incredibles && ver < (3, 5) => true,
                _ => false
            };
        }

        if (type == AssetType.Model || type == AssetType.JSP)
        {
            return platform switch
            {
                Platform.GameCube when game >= GameVersion.Incredibles && ver < (3, 5) => true,
                Platform.GameCube when game == GameVersion.BFBB && !ver.Value.InRange((3, 4, 0, 2), (3, 5)) => true,
                _ => false
            };
        }

        return false;
    }
}
