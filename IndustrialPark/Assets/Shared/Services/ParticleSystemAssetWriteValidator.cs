using EvilHop.Assets;
using System.Collections.Generic;

namespace IndustrialPark.Assets;

/// <summary>
/// Validates EvilHop write constraints for <see cref="ParticleSystemAsset.Flags"/>
/// on single-byte flag games (<see cref="GameVersion.N100F"/> and <see cref="GameVersion.BFBB"/>).
/// </summary>
internal static class ParticleSystemAssetWriteValidator
{
    internal const uint MaxSingleByteFlags = byte.MaxValue;

    internal static bool UsesSingleByteFlags(GameVersion game) =>
        game is GameVersion.N100F or GameVersion.BFBB;

    internal static bool TryValidateFlags(
        ParticleSystemAsset.Behavior flags,
        GameVersion game,
        out string errorMessage)
    {
        errorMessage = null;
        if (!UsesSingleByteFlags(game))
            return true;

        uint rawFlags = (uint)flags;
        if (rawFlags > MaxSingleByteFlags)
        {
            errorMessage =
                $"ParticleSystem Flags (0x{rawFlags:X8}) exceeds the 8-bit maximum (0x{MaxSingleByteFlags:X2}) supported by {game}.";
            return false;
        }

        return true;
    }

    internal static void Validate(ParticleSystemAsset asset, GameVersion game, List<string> errors)
    {
        if (asset == null || errors == null)
            return;

        if (!TryValidateFlags(asset.Flags, game, out string errorMessage))
            errors.Add(errorMessage);
    }
}
