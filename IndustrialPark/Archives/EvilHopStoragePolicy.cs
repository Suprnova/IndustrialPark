using EvilHop.Assets;
using EvilHop.Serialization;
using System.Collections.Generic;

namespace IndustrialPark.Archives;

/// <summary>
/// Explicit opt-in policy governing which asset types are stored natively as EvilHop-backed
/// <see cref="AssetHost"/> instances in <see cref="AssetRepository"/>.
///
/// Only non-rendered, parity-verified EvilHop v0.8.0 <see cref="SupportState.Typed"/> types
/// (starting with <see cref="AssetType.MorphTarget"/>, <see cref="AssetType.SceneSettings"/>,
/// and <see cref="AssetType.SlideProperty"/>) are opted in. Types with known layout divergences,
/// serialization limitations, renderer hooks, or WinForms/subscriber dependencies remain hosted
/// on transitional legacy <see cref="IndustrialPark.Assets.Asset"/> models.
/// </summary>
public static class EvilHopStoragePolicy
{
    private static readonly HashSet<AssetType> optInAssetTypes =
    [
        // EvilHop-typed assets unimplemented in legacy AssetService:
        AssetType.MorphTarget,
        AssetType.SceneSettings,
        AssetType.SlideProperty,

        // Parity-verified table asset types migrated to host-native TableAssetManager,
        // SoundManager, ArchiveTransformer, ModelTableControllers, and InternalSoundEditor:
        AssetType.CollisionTable,
        AssetType.JawDataTable,
        AssetType.LODTable,
        AssetType.PipeInfoTable,
        AssetType.SimpleShadowTable,
        AssetType.SoundInfo,

        // Parity-verified non-rendered asset types without renderer, ArchiveSubscriber,
        // table-merging, or legacy WinForms dependencies:
        AssetType.AttackTable,
        AssetType.CameraCurve,
        AssetType.Credits,
        AssetType.CutsceneTable,
        AssetType.OneLiner,
        AssetType.ReactiveAnimation,
        AssetType.Subtitles,
        AssetType.ThrowableTable,
        AssetType.VillainProperties
    ];

    public static IReadOnlySet<AssetType> OptInAssetTypes => optInAssetTypes;

    public static bool IsOptInAssetType(AssetType assetType) => optInAssetTypes.Contains(assetType);

    public static bool ShouldStoreAsEvilHop(AssetRecord record, GameVersion game, Platform platform)
    {
        if (record == null)
            return false;

        if (record.AssetKind.IsDynamic || record.AssetKind.IsJspInfo)
            return false;

        if (!optInAssetTypes.Contains(record.AssetType))
            return false;

        return AssetHost.GetEvilHopSupport(record, game, platform) == SupportState.Typed;
    }
}
