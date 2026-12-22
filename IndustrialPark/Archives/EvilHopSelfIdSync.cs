using EvilHop.Assets;
using EvilHop.Common;
using System.Buffers.Binary;
using static EvilHop.Assets.Physical;
using EvilAsset = EvilHop.Assets.Asset;

namespace IndustrialPark.Archives;

/// <summary>
/// Synchronizes an <see cref="AssetId"/> onto all EvilHop v0.8.0 embedded self-ID properties
/// exposed on <see cref="EvilHop.Assets.Asset.Physical"/>.
/// </summary>
internal static class EvilHopSelfIdSync
{
    internal readonly record struct SelfIdSnapshot(
        AssetId? BaseId,
        AssetId? TemplateBaseId,
        AssetId? EntityBaseId,
        AssetId? SoundInfoId,
        AssetId? CreditsId,
        AssetId? ShrapnelId,
        AssetId? SelfId,
        AssetId? CutsceneAssetId);

    /// <summary>
    /// Synchronizes embedded self-ID fields on <paramref name="asset"/>'s physical view to <paramref name="assetId"/>.
    /// When <paramref name="preserveExistingSpecialIds"/> is <see langword="true"/>, the values official archives
    /// hold in place of the asset's ID are kept, so an unedited archive saves unchanged.
    /// </summary>
    /// <remarks>
    /// Those values are zero <c>EntityBaseId</c>s, any <see cref="ICreditsAsset.CreditsId"/>,
    /// <see cref="IShrapnelAsset.ShrapnelId"/>s hashed from a prefix of the asset's name, and the byte-swapped
    /// <see cref="IBaseAsset.BaseId"/> of GameCube <see cref="SubtitlesAsset"/>s.
    /// </remarks>
    internal static void Sync(EvilAsset asset, AssetId assetId, bool preserveExistingSpecialIds = false)
    {
        if (asset?.Physical is not { } physical)
            return;

        AssetId EntityBaseId(AssetId existing) =>
            preserveExistingSpecialIds && existing.Value == 0 ? existing : assetId;

        if (physical is IBaseAsset baseAsset &&
            !(preserveExistingSpecialIds && asset is SubtitlesAsset &&
              baseAsset.BaseId.Value == BinaryPrimitives.ReverseEndianness(assetId.Value)))
            baseAsset.BaseId = assetId;

        if (physical is IDuplicatorAsset duplicatorAsset)
            duplicatorAsset.TemplateBaseId = assetId;

        if (physical is IEnemySBDynamicAsset enemySbAsset)
            enemySbAsset.EntityBaseId = EntityBaseId(enemySbAsset.EntityBaseId);

        if (physical is IEnemyIN2DynamicAsset enemyIn2Asset)
            enemyIn2Asset.EntityBaseId = EntityBaseId(enemyIn2Asset.EntityBaseId);

        if (physical is IEnemyRATSDynamicAsset enemyRatsAsset)
            enemyRatsAsset.EntityBaseId = EntityBaseId(enemyRatsAsset.EntityBaseId);

        if (physical is ITrainCarDynamicAsset trainCarAsset)
            trainCarAsset.EntityBaseId = EntityBaseId(trainCarAsset.EntityBaseId);

        if (physical is ICarryingCarryableObjectDynamicAsset carryableAsset)
            carryableAsset.EntityBaseId = EntityBaseId(carryableAsset.EntityBaseId);

        if (physical is ISoundInfoAsset soundInfoAsset)
            soundInfoAsset.SoundInfoId = assetId;

        if (physical is ISurfaceMapperAsset surfaceMapperAsset)
            surfaceMapperAsset.SelfId = assetId;

        if (physical is ICutsceneHeader cutsceneHeader)
            cutsceneHeader.AssetId = assetId;

        if (physical is IShrapnelAsset shrapnelAsset)
        {
            uint existing = shrapnelAsset.ShrapnelId.Value;
            bool preserve = preserveExistingSpecialIds
                && existing != 0
                && (existing == assetId.Value || IsShrapnelPrefixHash(asset.Name, existing));
            if (!preserve)
                shrapnelAsset.ShrapnelId = assetId;
        }

        if (physical is ICreditsAsset creditsAsset && !preserveExistingSpecialIds)
            creditsAsset.CreditsId = assetId;
    }

    internal static SelfIdSnapshot Capture(EvilAsset asset)
    {
        if (asset?.Physical is not { } physical)
            return default;

        return new SelfIdSnapshot(
            BaseId: physical is IBaseAsset baseAsset ? baseAsset.BaseId : null,
            TemplateBaseId: physical is IDuplicatorAsset duplicatorAsset ? duplicatorAsset.TemplateBaseId : null,
            EntityBaseId: physical switch
            {
                IEnemySBDynamicAsset enemySbAsset => enemySbAsset.EntityBaseId,
                IEnemyIN2DynamicAsset enemyIn2Asset => enemyIn2Asset.EntityBaseId,
                IEnemyRATSDynamicAsset enemyRatsAsset => enemyRatsAsset.EntityBaseId,
                ITrainCarDynamicAsset trainCarAsset => trainCarAsset.EntityBaseId,
                ICarryingCarryableObjectDynamicAsset carryableAsset => carryableAsset.EntityBaseId,
                _ => null
            },
            SoundInfoId: physical is ISoundInfoAsset soundInfoAsset ? soundInfoAsset.SoundInfoId : null,
            CreditsId: physical is ICreditsAsset creditsAsset ? creditsAsset.CreditsId : null,
            ShrapnelId: physical is IShrapnelAsset shrapnelAsset ? shrapnelAsset.ShrapnelId : null,
            SelfId: physical is ISurfaceMapperAsset surfaceMapperAsset ? surfaceMapperAsset.SelfId : null,
            CutsceneAssetId: physical is ICutsceneHeader cutsceneHeader ? cutsceneHeader.AssetId : null);
    }

    internal static void Restore(EvilAsset asset, in SelfIdSnapshot snapshot)
    {
        if (asset?.Physical is not { } physical)
            return;

        if (snapshot.BaseId.HasValue && physical is IBaseAsset baseAsset)
            baseAsset.BaseId = snapshot.BaseId.Value;

        if (snapshot.TemplateBaseId.HasValue && physical is IDuplicatorAsset duplicatorAsset)
            duplicatorAsset.TemplateBaseId = snapshot.TemplateBaseId.Value;

        if (snapshot.EntityBaseId.HasValue)
        {
            if (physical is IEnemySBDynamicAsset enemySbAsset)
                enemySbAsset.EntityBaseId = snapshot.EntityBaseId.Value;
            else if (physical is IEnemyIN2DynamicAsset enemyIn2Asset)
                enemyIn2Asset.EntityBaseId = snapshot.EntityBaseId.Value;
            else if (physical is IEnemyRATSDynamicAsset enemyRatsAsset)
                enemyRatsAsset.EntityBaseId = snapshot.EntityBaseId.Value;
            else if (physical is ITrainCarDynamicAsset trainCarAsset)
                trainCarAsset.EntityBaseId = snapshot.EntityBaseId.Value;
            else if (physical is ICarryingCarryableObjectDynamicAsset carryableAsset)
                carryableAsset.EntityBaseId = snapshot.EntityBaseId.Value;
        }

        if (snapshot.SoundInfoId.HasValue && physical is ISoundInfoAsset soundInfoAsset)
            soundInfoAsset.SoundInfoId = snapshot.SoundInfoId.Value;

        if (snapshot.CreditsId.HasValue && physical is ICreditsAsset creditsAsset)
            creditsAsset.CreditsId = snapshot.CreditsId.Value;

        if (snapshot.ShrapnelId.HasValue && physical is IShrapnelAsset shrapnelAsset)
            shrapnelAsset.ShrapnelId = snapshot.ShrapnelId.Value;

        if (snapshot.SelfId.HasValue && physical is ISurfaceMapperAsset surfaceMapperAsset)
            surfaceMapperAsset.SelfId = snapshot.SelfId.Value;

        if (snapshot.CutsceneAssetId.HasValue && physical is ICutsceneHeader cutsceneHeader)
            cutsceneHeader.AssetId = snapshot.CutsceneAssetId.Value;
    }

    private static bool IsShrapnelPrefixHash(string assetName, uint candidateId)
    {
        if (candidateId == 0 || string.IsNullOrEmpty(assetName))
            return false;

        for (int i = 1; i < assetName.Length; i++)
        {
            if (BKDRHash.Calculate(assetName.Substring(0, i)) == candidateId)
                return true;
        }

        return false;
    }
}
