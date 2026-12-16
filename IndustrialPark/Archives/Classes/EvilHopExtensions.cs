using System;
using System.Collections.Generic;
using EvilHop.Assets;
using EvilHop.Common;

namespace IndustrialPark;

/// <summary>
/// Editor helpers and constants for EvilHop.Common and EvilHop.Assets enums.
/// </summary>
public static class EvilHopExtensions
{
    /// <summary>4-letter asset type code "TRCK" (not yet named in EvilHop 0.6.0).</summary>
    public const AssetType AssetTypeTrack = (AssetType)0x5452434Bu;

    /// <summary>4-letter asset type code "UIFN" (not yet named in EvilHop 0.6.0).</summary>
    public const AssetType AssetTypeUIFN = (AssetType)0x5549464Eu;

    // Three DYNA subtype hashes not yet named in EvilHop 0.6.0 (DynamicKind accepts any uint hash).
    public const DynamicKind DynamicKindWaterHose = (DynamicKind)0x03E64AEBu;
    public const DynamicKind DynamicKindEnemySB = (DynamicKind)0x5B1CC119u;
    public const DynamicKind DynamicKindCameraTransitionPath = (DynamicKind)0xBBA5036Au;

    private static readonly HashSet<uint> KnownAssetTypeCodes = BuildKnownAssetTypeCodes();
    private static readonly HashSet<uint> KnownDynamicKindHashes = BuildKnownDynamicKindHashes();

    private static HashSet<uint> BuildKnownAssetTypeCodes()
    {
        var set = new HashSet<uint>();
        foreach (AssetType value in Enum.GetValues<AssetType>())
            set.Add((uint)value);
        set.Add((uint)AssetTypeTrack);
        set.Add((uint)AssetTypeUIFN);
        return set;
    }

    private static HashSet<uint> BuildKnownDynamicKindHashes()
    {
        var set = new HashSet<uint>();
        foreach (DynamicKind value in Enum.GetValues<DynamicKind>())
            set.Add((uint)value);
        set.Add((uint)DynamicKindWaterHose);
        set.Add((uint)DynamicKindEnemySB);
        set.Add((uint)DynamicKindCameraTransitionPath);
        return set;
    }

    public static bool IsIncrediblesOrTssm(this GameVersion game) =>
        game is GameVersion.Incredibles or GameVersion.TSSM;

    public static bool IsIncrediblesOrTssm(this GameVersion? game) =>
        game is GameVersion.Incredibles or GameVersion.TSSM;

    public static bool IsKnownAssetType(this AssetType assetType) =>
        KnownAssetTypeCodes.Contains((uint)assetType);

    public static bool IsKnownDynamicKind(this DynamicKind kind) =>
        KnownDynamicKindHashes.Contains((uint)kind);

    /// <summary>
    /// Converts an EvilHop.Common.AssetType (big-endian 4-byte code) to a 4-character string
    /// preserving all 256 byte values losslessly (ISO-8859-1 / 1:1 char-to-byte).
    /// </summary>
    public static string GetCode(this AssetType assetType)
    {
        uint v = (uint)assetType;
        return new string(
        [
            (char)((v >> 24) & 0xFF),
            (char)((v >> 16) & 0xFF),
            (char)((v >> 8) & 0xFF),
            (char)(v & 0xFF),
        ]);
    }

    /// <summary>
    /// Converts a 1..4 character asset type code (right-padded with spaces to 4 bytes)
    /// into an EvilHop.Common.AssetType.
    /// </summary>
    public static AssetType AssetTypeFromCode(string code)
    {
        if (string.IsNullOrEmpty(code))
            throw new ArgumentException("Asset type code must not be empty.", nameof(code));
        if (code.Length > 4)
            throw new ArgumentException("Asset type code must be at most 4 characters.", nameof(code));

        string padded = code.Length == 4 ? code : code.PadRight(4, ' ');
        uint value = ((uint)(byte)padded[0] << 24)
                   | ((uint)(byte)padded[1] << 16)
                   | ((uint)(byte)padded[2] << 8)
                   | (uint)(byte)padded[3];
        return (AssetType)value;
    }

    public static bool TryAssetTypeFromCode(string code, out AssetType assetType)
    {
        if (string.IsNullOrEmpty(code) || code.Length > 4)
        {
            assetType = default;
            return false;
        }

        assetType = AssetTypeFromCode(code);
        return true;
    }
}
