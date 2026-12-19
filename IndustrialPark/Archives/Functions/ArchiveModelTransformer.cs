using EvilHop.Serialization;
using IndustrialPark.Assets;
using SharpDX;
using System.Collections.Generic;

namespace IndustrialPark.Archives;

public static class ArchiveModelTransformer
{
    public static IEnumerable<AssetType> ScalableAssetTypesOnArchive(Archive archive) =>
        ArchiveScaleSnapshotService.Default.ScalableAssetTypesOnArchive(archive);

    public sealed record BakeModelWorkItem(
        Archive OwnerArchive,
        uint SourceModelAssetId,
        int LayerIndex,
        bool SourceIsEvilHop,
        AssetType SourceAssetType,
        FormatProfile SourceFormatProfile,
        GameVersion OwnerGame,
        Platform OwnerPlatform,
        FormatProfile OwnerFormatProfile,
        string NewAssetName,
        uint NewAssetId,
        AssetRecord DetachedRecord);

    public sealed record JspScaleWorkItem(
        uint AssetId,
        string AssetName,
        Platform Platform,
        bool IsJspInfo,
        byte[] RawData,
        AssetRecord DetachedRecord);

    public sealed record ApplyScaleSnapshot(
        Vector3 Factor,
        bool BakeEntityUnproportionalScales,
        bool BakeNpcsVilScales,
        IReadOnlyList<AssetHost> CandidateHosts,
        IReadOnlyList<BakeModelWorkItem> BakeWorkItems,
        IReadOnlyDictionary<uint, uint> BakedModelIdByHostId,
        IReadOnlyList<JspScaleWorkItem> JspWorkItems,
        IReadOnlyList<string> Messages);

    public sealed record PreparedBakedModel(
        Archive OwnerArchive,
        int LayerIndex,
        uint NewAssetId,
        AssetHost NewHost);

    public sealed record PreparedApplyScale(
        Vector3 Factor,
        bool BakeEntityUnproportionalScales,
        bool BakeNpcsVilScales,
        IReadOnlyList<AssetHost> CandidateHosts,
        IReadOnlyList<PreparedBakedModel> BakedModels,
        IReadOnlyDictionary<uint, uint> BakedModelIdByHostId,
        IReadOnlyDictionary<uint, byte[]> ScaledJspPayloads,
        IReadOnlyList<string> Messages);

    public static ApplyScaleSnapshot CaptureApplyScaleSnapshot(
        Archive archive,
        Vector3 factor,
        IEnumerable<AssetType> assetTypes = null,
        bool bakeEntityUnproportionalScales = true,
        bool bakeNpcsVilScales = false,
        IArchiveHost host = null) =>
        ArchiveScaleSnapshotService.Default.CaptureApplyScaleSnapshot(
            archive,
            factor,
            assetTypes,
            bakeEntityUnproportionalScales,
            bakeNpcsVilScales,
            host);

    public static PreparedApplyScale PrepareApplyScale(ApplyScaleSnapshot snapshot) =>
        ArchiveScaleSnapshotService.PrepareApplyScale(snapshot);

    public static List<AssetHost> ApplyPreparedScale(
        Archive archive,
        PreparedApplyScale prepared,
        bool notifyPerHost = false) =>
        ArchiveScaleSnapshotService.Default.ApplyPreparedScale(archive, prepared, notifyPerHost);

    public static List<AssetHost> ApplyScale(
        Archive archive,
        Vector3 factor,
        IEnumerable<AssetType> assetTypes = null,
        bool bakeEntityUnproportionalScales = true,
        bool bakeNpcsVilScales = false,
        IArchiveHost host = null,
        bool notifyPerHost = true) =>
        ArchiveScaleSnapshotService.Default.ApplyScale(
            archive,
            factor,
            assetTypes,
            bakeEntityUnproportionalScales,
            bakeNpcsVilScales,
            host,
            notifyPerHost);

    public static uint ApplyBakeScale(string assetName, uint modelAssetId, Vector3 scale, IArchiveHost host = null) =>
        ArchiveModelBakeService.ApplyBakeScale(assetName, modelAssetId, scale, host);

    public static uint ApplyBakeScaleLocal(Archive archive, AssetHost modelHost, Vector3 scale) =>
        ArchiveModelBakeService.ApplyBakeScaleLocal(archive, modelHost, scale);

    public static uint ApplyBakeScaleLocal(Archive archive, Asset model, Vector3 scale) =>
        ArchiveModelBakeService.ApplyBakeScaleLocal(archive, model, scale);

    public static uint ApplyBakeRotation(uint modelAssetId, float yaw, float pitch, float roll, IArchiveHost host = null) =>
        ArchiveModelBakeService.ApplyBakeRotation(modelAssetId, yaw, pitch, roll, host);

    public static uint ApplyBakeRotationLocal(Archive archive, AssetMODL model, float yaw, float pitch, float roll) =>
        ArchiveModelBakeService.ApplyBakeRotationLocal(archive, model, yaw, pitch, roll);
}
