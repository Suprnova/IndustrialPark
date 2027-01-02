using EvilHop.Assets;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Globalization;
using EvilEntityAsset = EvilHop.Assets.EntityAsset;
using LegacyEntityAsset = IndustrialPark.Assets.EntityAsset;

namespace IndustrialPark.Archives;

public static class ArchiveModelBakeService
{
    public static bool IsBakeableModelHost(AssetHost candidate)
    {
        if (candidate == null)
            return false;

        if (candidate.IsEvilHopBacked)
            return (candidate.AssetType == AssetType.Model && candidate.EvilHopAsset is PayloadAsset)
                || candidate.EvilHopAsset is ModelInfoAsset;

        return candidate.LegacyAsset is AssetMODL || candidate.LegacyAsset is IAssetWithModel;
    }

    public static bool TryGetModelIdRequiringBake(
        AssetHost assetHost,
        bool isUnproportional,
        bool bakeEntityUnproportionalScales,
        bool bakeNpcsVilScales,
        out uint modelAssetId)
    {
        modelAssetId = 0;

        if (assetHost.IsEvilHopBacked)
        {
            if (assetHost.EvilHopAsset is EvilEntityAsset placeable && placeable is not (PlayerAsset or UIAsset or UIFontAsset))
            {
                if (placeable is NPCAsset or VillainAsset)
                {
                    if (bakeNpcsVilScales)
                    {
                        modelAssetId = placeable.Physical.ModelId.Value;
                        return true;
                    }
                }
                else if (isUnproportional && bakeEntityUnproportionalScales)
                {
                    modelAssetId = placeable.Physical.ModelId.Value;
                    return true;
                }
            }
            return false;
        }

        if (assetHost.LegacyAsset is LegacyEntityAsset legacyPlaceable && legacyPlaceable is not (AssetPLYR or AssetUI or AssetUIFT))
        {
            if (legacyPlaceable is AssetNPC or AssetVIL)
            {
                if (bakeNpcsVilScales)
                {
                    modelAssetId = legacyPlaceable.Model;
                    return true;
                }
            }
            else if (isUnproportional && bakeEntityUnproportionalScales)
            {
                modelAssetId = legacyPlaceable.Model;
                return true;
            }
        }

        return false;
    }

    public static AssetHost BuildDetachedBakedModelHost(ArchiveModelTransformer.BakeModelWorkItem item, Vector3 scale)
    {
        AssetRecord record = item.DetachedRecord;

        if (item.SourceIsEvilHop)
        {
            if (item.SourceAssetType == AssetType.Model && record.Data.Length > 0)
            {
                var tempModl = new AssetMODL(item.NewAssetName, record.Data);
                tempModl.ApplyScale(scale);
                record = record with { Data = tempModl.Data, FileSize = tempModl.Data.Length };
            }

            var newHost = AssetHost.FromRecord(record, preferEvilHop: true, formatProfile: item.SourceFormatProfile);
            if (item.NewAssetId != item.SourceModelAssetId)
                newHost.SyncEmbeddedSelfIds(force: true);

            if (newHost.IsEvilHopBacked && newHost.TryGetEvilHopAsset(out ModelInfoAsset minf))
                ApplyScaleToModelInfoAsset(minf, scale);

            return newHost;
        }

        var legacyOrPromotedHost = Archive.CreateAssetHostForStorage(
            record,
            item.OwnerGame,
            item.OwnerPlatform,
            testBuild: false,
            out _,
            item.OwnerFormatProfile);

        if (legacyOrPromotedHost.IsEvilHopBacked && legacyOrPromotedHost.TryGetEvilHopAsset(out ModelInfoAsset evilMinf))
            ApplyScaleToModelInfoAsset(evilMinf, scale);
        else if (legacyOrPromotedHost.LegacyAsset is AssetMODL modl)
            modl.ApplyScale(scale);
        else if (legacyOrPromotedHost.LegacyAsset is IAssetWithModel withModel)
            withModel.ApplyScale(scale);

        return legacyOrPromotedHost;
    }

    public static bool TryResolveBakeScaleTargetArchive(uint modelAssetId, IArchiveHost host, out Archive modelArchive)
    {
        host ??= ArchiveHostDefaults.Current;
        modelArchive = null;
        int count = 0;

        foreach (var archive in host.Workspace.OpenArchives)
        {
            if (archive != null && archive.TryGetHost(modelAssetId, out AssetHost candidate) && IsBakeableModelHost(candidate))
            {
                modelArchive = archive;
                count++;
                if (count > 1)
                {
                    modelArchive = null;
                    return false;
                }
            }
        }

        return count == 1;
    }

    public static bool TryResolveBakeRotationTargetArchive(uint modelAssetId, IArchiveHost host, out Archive modelArchive)
    {
        host ??= ArchiveHostDefaults.Current;
        modelArchive = null;
        int count = 0;

        foreach (var archive in host.Workspace.OpenArchives)
        {
            if (archive != null && archive.TryGetAsset(modelAssetId, out AssetMODL _))
            {
                modelArchive = archive;
                count++;
                if (count > 1)
                {
                    modelArchive = null;
                    return false;
                }
            }
        }

        return count == 1;
    }

    public static uint ApplyBakeScale(string assetName, uint modelAssetId, Vector3 scale, IArchiveHost host = null)
    {
        host ??= ArchiveHostDefaults.Current;

        if (scale.X == 1f && scale.Y == 1f && scale.Z == 1f)
        {
            host.Prompts.ShowMessage("Bake scale not applied as the scale vector is (1, 1, 1).");
            return modelAssetId;
        }

        (Archive archive, AssetHost modelHost) bsmc = (null, null);
        int count = 0;

        foreach (var archive in host.Workspace.OpenArchives)
            if (archive != null && archive.TryGetHost(modelAssetId, out AssetHost candidate) && IsBakeableModelHost(candidate))
            {
                bsmc = (archive, candidate);
                count++;
                if (count > 1)
                {
                    host.Prompts.ShowMessage($"Unable to bake scale for asset {assetName}: model 0x{modelAssetId:X8} found in more than one open archive.");
                    return modelAssetId;
                }
            }

        if (count == 0)
            host.Prompts.ShowMessage($"Unable to bake scale for asset {assetName}: model 0x{modelAssetId:X8} not found in open archives.");
        else if (count == 1)
            return ApplyBakeScaleLocal(bsmc.archive, bsmc.modelHost, scale);

        return modelAssetId;
    }

    internal static string BuildBakedScaleAssetName(string assetName, Vector3 scale) =>
        string.Create(CultureInfo.InvariantCulture, $"{assetName}_{scale.X:.0###########}_{scale.Y:.0###########}_{scale.Z:.0###########}");

    internal static string BuildBakedRotationAssetName(string assetName, float yaw, float pitch, float roll) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{assetName}_{MathUtil.RadiansToDegrees(yaw):.0###########}_{MathUtil.RadiansToDegrees(pitch):.0###########}_{MathUtil.RadiansToDegrees(roll):.0###########}");

    public static uint ApplyBakeScaleLocal(Archive archive, AssetHost modelHost, Vector3 scale)
    {
        if (!modelHost.IsEvilHopBacked && modelHost.LegacyAsset != null)
            return ApplyBakeScaleLocal(archive, modelHost.LegacyAsset, scale);

        var record = modelHost.ToAssetRecord();
        var newAssetName = BuildBakedScaleAssetName(record.AssetName, scale);
        var newAssetId = AssetRecord.BKDRHash(newAssetName);

        if (!archive.ContainsAsset(newAssetId))
        {
            record = record with
            {
                AssetName = newAssetName,
                AssetID = newAssetId
            };

            if (modelHost.AssetType == AssetType.Model && record.Data.Length > 0)
            {
                var tempModl = new AssetMODL(newAssetName, record.Data);
                tempModl.ApplyScale(scale);
                record = record with { Data = tempModl.Data, FileSize = tempModl.Data.Length };
            }

            var layerIndex = archive.GetLayerFromAssetID(modelHost.AssetID);
            var newHost = AssetHost.FromRecord(record, preferEvilHop: true, formatProfile: modelHost.FormatProfile);
            if (newAssetId != modelHost.AssetID)
                newHost.SyncEmbeddedSelfIds(force: true);

            if (newHost.IsEvilHopBacked && newHost.TryGetEvilHopAsset(out ModelInfoAsset minf))
                ApplyScaleToModelInfoAsset(minf, scale);

            archive.AddNewAssetHost(newHost, layerIndex);
        }

        return newAssetId;
    }

    public static uint ApplyBakeScaleLocal(Archive archive, IndustrialPark.Assets.Asset model, Vector3 scale)
    {
        var record = AssetService.BuildAssetRecord(model, archive.Platform);
        var newAssetName = BuildBakedScaleAssetName(record.AssetName, scale);
        var newAssetId = AssetRecord.BKDRHash(newAssetName);

        if (!archive.ContainsAsset(newAssetId))
        {
            record = record with
            {
                AssetName = newAssetName,
                AssetID = newAssetId
            };

            var layerIndex = archive.GetLayerFromAssetID(model.assetID);

            var newHost = Archive.CreateAssetHostForStorage(
                record,
                archive.Game,
                archive.Platform,
                testBuild: false,
                out _,
                archive.FormatProfile);
            if (newHost.IsEvilHopBacked && newHost.TryGetEvilHopAsset(out ModelInfoAsset evilMinf))
                ApplyScaleToModelInfoAsset(evilMinf, scale);
            else if (newHost.LegacyAsset is AssetMODL modl)
                modl.ApplyScale(scale);
            else if (newHost.LegacyAsset is IAssetWithModel withModel)
                withModel.ApplyScale(scale);

            archive.AddNewAssetHost(newHost, layerIndex);
        }

        return newAssetId;
    }

    public static void ApplyScaleToModelInfoAsset(ModelInfoAsset minf, Vector3 scale)
    {
        var parameters = minf?.Parameters;
        if (parameters == null)
            return;

        uint scaleHash = (uint)EMinfParamType.ScaleModel;
        for (int i = 0; i < parameters.Count; i++)
        {
            var param = parameters[i];
            if (param != null && (uint)param.HashId == scaleHash)
            {
                Vector3 prev = MinfScaleParameterCodec.ParseScaleVector(param.Value);
                Vector3 next = new Vector3(prev.X * scale.X, prev.Y * scale.Y, prev.Z * scale.Z);
                if (!MinfScaleParameterCodec.IsFiniteVector(next))
                    next = Vector3.One;

                param.Value = MinfScaleParameterCodec.FormatScaleVector(next);
                return;
            }
        }

        Vector3 targetScale = MinfScaleParameterCodec.IsFiniteVector(scale) ? scale : Vector3.One;
        parameters.Add(new ModelInfoParameter
        {
            HashId = scaleHash,
            Value = MinfScaleParameterCodec.FormatScaleVector(targetScale)
        });
    }

    public static uint ApplyBakeRotation(uint modelAssetId, float yaw, float pitch, float roll, IArchiveHost host = null)
    {
        host ??= ArchiveHostDefaults.Current;

        if (yaw == 0f && pitch == 0f && roll == 0f)
        {
            host.Prompts.ShowMessage("Bake rotation not applied as the rotation vector is (0, 0, 0).");
            return modelAssetId;
        }

        (Archive archive, AssetMODL model) bsmc = (null, null);
        int count = 0;

        foreach (var archive in host.Workspace.OpenArchives)
            if (archive != null && archive.TryGetAsset(modelAssetId, out AssetMODL model))
            {
                bsmc = (archive, model);
                count++;
                if (count > 1)
                {
                    host.Prompts.ShowMessage("Unable to bake rotation: model found in more than one open archive.");
                    return modelAssetId;
                }
            }

        if (count == 0)
            host.Prompts.ShowMessage("Unable bake rotation: model not found in open archives.");
        else if (count == 1)
            return ApplyBakeRotationLocal(bsmc.archive, bsmc.model, yaw, pitch, roll);

        return modelAssetId;
    }

    public static uint ApplyBakeRotationLocal(Archive archive, AssetMODL model, float yaw, float pitch, float roll)
    {
        var record = AssetService.BuildAssetRecord(model, archive.Platform);
        var newAssetName = BuildBakedRotationAssetName(record.AssetName, yaw, pitch, roll);
        var newAssetId = AssetRecord.BKDRHash(newAssetName);

        if (!archive.ContainsAsset(newAssetId))
        {
            record = record with
            {
                AssetName = newAssetName,
                AssetID = newAssetId
            };

            var layerIndex = archive.GetLayerFromAssetID(model.assetID);

            var newHost = Archive.CreateAssetHostForStorage(
                record,
                archive.Game,
                archive.Platform,
                testBuild: false,
                out _,
                archive.FormatProfile);
            if (newHost.LegacyAsset is AssetMODL newModel)
                newModel.ApplyRotation(yaw, pitch, roll);
            else if (newHost.AssetType == AssetType.Model && record.Data.Length > 0)
            {
                var tempModl = new AssetMODL(newAssetName, record.Data);
                tempModl.ApplyRotation(yaw, pitch, roll);
                record = record with { Data = tempModl.Data, FileSize = tempModl.Data.Length };
                newHost = Archive.CreateAssetHostForStorage(
                    record,
                    archive.Game,
                    archive.Platform,
                    testBuild: false,
                    out _,
                    archive.FormatProfile);
            }

            archive.AddNewAssetHost(newHost, layerIndex);
        }

        return newAssetId;
    }
}
