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
/// Explicit, audited allowlist of known divergences between EvilHop v0.10.0 and legacy IndustrialPark codecs.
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
            "AssetService.ConvertRecordToAsset maps AssetType.MorphTarget to AssetGeneric (NotImplemented)."),

        new(
            AssetType.SceneSettings,
            Game: null,
            Platform: null,
            ParityDivergenceCategory.UnimplementedInIndustrialPark,
            "AssetService.ConvertRecordToAsset maps AssetType.SceneSettings to AssetGenericBase (NotImplemented)."),

        new(
            AssetType.SlideProperty,
            Game: null,
            Platform: null,
            ParityDivergenceCategory.UnimplementedInIndustrialPark,
            "AssetService.ConvertRecordToAsset maps AssetType.SlideProperty to AssetGenericBase (NotImplemented)."),

        new(
            AssetType.Cutscene,
            Game: null,
            Platform: null,
            ParityDivergenceCategory.KnownEvilHopSerializationLimitation,
            "EvilHop v0.10.0 CutsceneAsset leaves chunked media data unmodeled; synthetic default CutsceneAsset lacks header/chunk tables required by AssetCSN.")
    ];

    public static IReadOnlyList<DynamicKindDivergence> DynamicKindDivergences { get; } =
    [
        new(
            DynamicKind.CarryingCarryableObject,
            Game: GameVersion.Ratatouille,
            Version: 1,
            Platform: null,
            ParityDivergenceCategory.UnimplementedInIndustrialPark,
            "AssetService.ConvertRecordToAsset maps DynamicKind.CarryingCarryableObject to DynaGeneric (NotImplemented)."),

        new(
            DynamicKind.FlameEmitter,
            Game: GameVersion.TSSM,
            Version: 4,
            Platform: null,
            ParityDivergenceCategory.KnownLayoutDivergence,
            "Legacy DynaGObjectFlameEmitter checks Position != record.Data.Length instead of excluding trailing links, misreading 4 link bytes as Unknown44 on TSSM where EvilHop FormatProfile.FlameEmitterHasSound is false.")
    ];

    public static AssetTypeDivergence? FindMatch(AssetType assetType, GameVersion game, Platform platform) =>
        AssetTypeDivergences.FirstOrDefault(entry => entry.Matches(assetType, game, platform));

    public static DynamicKindDivergence? FindMatch(DynamicKind dynamicKind, GameVersion game, short version, Platform platform) =>
        DynamicKindDivergences.FirstOrDefault(entry => entry.Matches(dynamicKind, game, version, platform));
}
