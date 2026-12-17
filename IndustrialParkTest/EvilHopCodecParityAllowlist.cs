#nullable enable
using System.Collections.Generic;
using System.Linq;

namespace IndustrialParkTest;

public enum ParityDivergenceCategory
{
    UnimplementedInIndustrialPark,
    KnownHeaderIdDivergence,
    SkipBuildTesting,
    KnownLayoutDivergence,
    KnownEvilHopSerializationLimitation
}

public sealed record AssetTypeDivergence(
    AssetType AssetType,
    GameVersion? Game,
    Platform? Platform,
    ParityDivergenceCategory Category,
    string Reason)
{
    public bool Matches(AssetType assetType, GameVersion game, Platform platform) =>
        AssetType == assetType &&
        (!Game.HasValue || Game.Value == game) &&
        (!Platform.HasValue || Platform.Value == platform);
}

public sealed record DynamicKindDivergence(
    DynamicKind DynamicKind,
    GameVersion? Game,
    short? Version,
    Platform? Platform,
    ParityDivergenceCategory Category,
    string Reason)
{
    public bool Matches(DynamicKind dynamicKind, GameVersion game, short version, Platform platform) =>
        DynamicKind == dynamicKind &&
        (!Game.HasValue || Game.Value == game) &&
        (!Version.HasValue || Version.Value == version) &&
        (!Platform.HasValue || Platform.Value == platform);
}

/// <summary>
/// Explicit, audited allowlist of known divergences between EvilHop v0.7.0 and legacy IndustrialPark codecs.
/// Every entry must carry a concrete category and reason so coverage gaps are never silent, and the harness
/// verifies each entry still reproduces so fixed codecs are promoted to full byte-parity enforcement.
/// </summary>
public static class EvilHopCodecParityAllowlist
{
    public static IReadOnlyList<AssetTypeDivergence> AssetTypeDivergences { get; } =
    [
        new(
            AssetType.MorphTarget,
            Game: null,
            Platform: null,
            ParityDivergenceCategory.UnimplementedInIndustrialPark,
            "AssetService.ConvertHeaderToAsset maps AssetType.MorphTarget to AssetGeneric (NotImplemented)."),

        new(
            AssetType.SceneSettings,
            Game: null,
            Platform: null,
            ParityDivergenceCategory.UnimplementedInIndustrialPark,
            "AssetService.ConvertHeaderToAsset maps AssetType.SceneSettings to AssetGenericBase (NotImplemented)."),

        new(
            AssetType.SlideProperty,
            Game: null,
            Platform: null,
            ParityDivergenceCategory.UnimplementedInIndustrialPark,
            "AssetService.ConvertHeaderToAsset maps AssetType.SlideProperty to AssetGenericBase (NotImplemented)."),

        new(
            AssetType.Cutscene,
            Game: null,
            Platform: null,
            ParityDivergenceCategory.KnownEvilHopSerializationLimitation,
            "EvilHop v0.7.0 CutsceneAsset leaves chunked media data unmodeled; synthetic default CutsceneAsset lacks header/chunk tables required by AssetCSN."),

        new(
            AssetType.CameraCurve,
            Game: null,
            Platform: null,
            ParityDivergenceCategory.KnownLayoutDivergence,
            "AssetCCRV.Serialize does not call SerializeLinks, omitting the 32-byte BaseAsset link table emitted by EvilHop CameraCurveAsset."),

        new(
            AssetType.CutsceneManager,
            Game: GameVersion.ROTU,
            Platform: null,
            ParityDivergenceCategory.KnownLayoutDivergence,
            "AssetCSNM serializes 4 extra bytes before Links on ROTU compared to EvilHop CutsceneManagerAsset (236 vs 232 bytes)."),

        new(
            AssetType.DashTrack,
            Game: GameVersion.Incredibles,
            Platform: null,
            ParityDivergenceCategory.KnownLayoutDivergence,
            "AssetDTRK reads 12 trailing bytes (LastTriangle, LastPositionX, LastPositionY) that EvilHop DashTrackAsset does not serialize."),

        new(
            AssetType.DestructibleAsset,
            Game: null,
            Platform: null,
            ParityDivergenceCategory.KnownLayoutDivergence,
            "AssetDEST.Serialize appends a trailing 0xFDFDFDFD sentinel word not emitted by EvilHop DestructibleAsset."),

        new(
            AssetType.DiscoFloor,
            Game: null,
            Platform: null,
            ParityDivergenceCategory.KnownLayoutDivergence,
            "AssetDSCO computes prefix string offsets without accounting for the 32-byte BaseAsset link section, differing by 0x20 per link from EvilHop DiscoFloorAsset."),

        new(
            AssetType.ParticleSystem,
            Game: GameVersion.TSSM,
            Platform: null,
            ParityDivergenceCategory.KnownLayoutDivergence,
            "AssetPARS serializes 4 extra bytes before Links on TSSM compared to EvilHop ParticleSystemAsset (68 vs 64 bytes)."),

        new(
            AssetType.ParticleSystem,
            Game: GameVersion.ROTU,
            Platform: null,
            ParityDivergenceCategory.KnownLayoutDivergence,
            "AssetPARS serializes 4 extra bytes before Links on ROTU compared to EvilHop ParticleSystemAsset (68 vs 64 bytes)."),

        new(
            AssetType.ParticleSystem,
            Game: GameVersion.Ratatouille,
            Platform: null,
            ParityDivergenceCategory.KnownLayoutDivergence,
            "AssetPARS serializes 4 extra bytes before Links on Ratatouille compared to EvilHop ParticleSystemAsset (68 vs 64 bytes)."),

        new(
            AssetType.Pendulum,
            Game: GameVersion.Incredibles,
            Platform: null,
            ParityDivergenceCategory.KnownLayoutDivergence,
            "AssetPEND omits 12 bytes emitted by EvilHop PendulumAsset on Incredibles (160 vs 172 bytes)."),

        new(
            AssetType.Pendulum,
            Game: GameVersion.TSSM,
            Platform: null,
            ParityDivergenceCategory.KnownLayoutDivergence,
            "AssetPEND omits 12 bytes emitted by EvilHop PendulumAsset on TSSM (160 vs 172 bytes)."),

        new(
            AssetType.Pendulum,
            Game: GameVersion.ROTU,
            Platform: null,
            ParityDivergenceCategory.KnownLayoutDivergence,
            "AssetPEND omits 12 bytes emitted by EvilHop PendulumAsset on ROTU (160 vs 172 bytes)."),

        new(
            AssetType.Pendulum,
            Game: GameVersion.Ratatouille,
            Platform: null,
            ParityDivergenceCategory.KnownLayoutDivergence,
            "AssetPEND omits 12 bytes emitted by EvilHop PendulumAsset on Ratatouille (160 vs 172 bytes)."),

        new(
            AssetType.SplinePath,
            Game: GameVersion.Incredibles,
            Platform: null,
            ParityDivergenceCategory.KnownLayoutDivergence,
            "AssetSPLP.Serialize does not call SerializeLinks, omitting the 32-byte BaseAsset link table emitted by EvilHop SplinePathAsset."),

        new(
            AssetType.Subtitles,
            Game: GameVersion.Incredibles,
            Platform: Platform.GameCube,
            ParityDivergenceCategory.KnownLayoutDivergence,
            "AssetSUBT.Serialize writes little-endian bytes even when targeting big-endian GameCube."),

        new(
            AssetType.Subtitles,
            Game: GameVersion.ROTU,
            Platform: Platform.GameCube,
            ParityDivergenceCategory.KnownLayoutDivergence,
            "AssetSUBT.Serialize writes little-endian bytes even when targeting big-endian GameCube.")
    ];

    public static IReadOnlyList<DynamicKindDivergence> DynamicKindDivergences { get; } =
    [
        // All 19 EvilHop v0.7.0 Typed DynamicKinds currently achieve full bidirectional byte parity.
    ];

    public static AssetTypeDivergence? FindMatch(AssetType assetType, GameVersion game, Platform platform) =>
        AssetTypeDivergences.FirstOrDefault(entry => entry.Matches(assetType, game, platform));

    public static DynamicKindDivergence? FindMatch(DynamicKind dynamicKind, GameVersion game, short version, Platform platform) =>
        DynamicKindDivergences.FirstOrDefault(entry => entry.Matches(dynamicKind, game, version, platform));
}
