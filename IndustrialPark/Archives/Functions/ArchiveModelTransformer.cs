using EvilHop.Assets;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using EvilAsset = EvilHop.Assets.Asset;
using EvilEntityAsset = EvilHop.Assets.EntityAsset;
using LegacyEntityAsset = IndustrialPark.Assets.EntityAsset;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialPark.Archives;

public static class ArchiveModelTransformer
{
    public static IEnumerable<AssetType> ScalableAssetTypesOnArchive(Archive archive) => archive.Hosts
        .Where(host => IsScalableHost(archive, host))
        .Select(host => host.AssetType)
        .Distinct();

    private static bool IsScalableHost(Archive archive, AssetHost host)
    {
        if (host.IsEvilHopBacked)
        {
            var evil = host.EvilHopAsset;
            if (evil is VolumeAsset or TriggerAsset or MovePointAsset or SoundFXAsset or SoundEffectAsset
                or BoulderAsset or SoundGroupAsset or PickupAsset or EvilEntityAsset
                or DuplicatorAsset or LightAsset or ZipLineAsset or RingDynamicAsset
                or EnemySBDynamicAsset or EnemyIN2DynamicAsset or EnemyRATSDynamicAsset
                or CameraAsset or MarkerAsset or PointerDynamicAsset
                or CameraPresetDynamicAsset or ContextObjectSpringboardDynamicAsset
                or FreezableObjectDynamicAsset or INPickupDynamicAsset
                or InteractionSwitchLeverDynamicAsset or InterestPointerDynamicAsset
                or VentDynamicAsset
                or EffectFlamethrowerDynamicAsset or EffectLightDynamicAsset
                or EffectLightningDynamicAsset or EffectParticleGeneratorDynamicAsset
                or EffectRumbleSphericalEmitterDynamicAsset or EffectScreenWarpDynamicAsset
                or EffectSmokeEmitterDynamicAsset
                or LODTableAsset or FlyAsset)
                return true;

            if (archive.Game == GameVersion.BFBB && host.AssetType == AssetType.JSP && evil is PayloadAsset)
                return true;

            return false;
        }

        var asset = host.LegacyAsset;
        if (asset == null)
            return false;

        return asset is IPositionableAsset ||
            asset is AssetSGRP ||
            (archive.Game == GameVersion.BFBB && asset is AssetJSP) ||
            (archive.Game == GameVersion.BFBB && asset is AssetJSP_INFO) ||
            asset is AssetLODT ||
            asset is AssetFLY;
    }

    public static List<AssetHost> ApplyScale(
        Archive archive,
        Vector3 factor,
        IEnumerable<AssetType> assetTypes = null,
        bool bakeEntityUnproportionalScales = true,
        bool bakeNpcsVilScales = false,
        IArchiveHost host = null,
        bool notifyPerHost = true)
    {
        host ??= archive?.Host ?? ArchiveHostDefaults.Current;

        if (archive == null)
            return new List<AssetHost>();

        if (factor.X == 1f && factor.Y == 1f && factor.Z == 1f)
        {
            host.Prompts.ShowMessage("Scale not applied as the scale vector is (1, 1, 1).");
            return new List<AssetHost>();
        }

        float singleFactor = (factor.X + factor.Y + factor.Z) / 3;
        var numFactor = new NumVector3(factor.X, factor.Y, factor.Z);

        HashSet<AssetType> assetTypeFilter = assetTypes != null
            ? new HashSet<AssetType>(assetTypes)
            : null;

        if (assetTypeFilter != null && assetTypeFilter.Count == 0)
            return new List<AssetHost>();

        var hosts = assetTypeFilter == null
            ? archive.Hosts.ToArray()
            : archive.Hosts.Where(h => assetTypeFilter.Contains(h.AssetType)).ToArray();

        var mutatedHosts = new List<AssetHost>(hosts.Length);
        foreach (AssetHost assetHost in hosts)
        {
            bool mutated = assetHost.IsEvilHopBacked
                ? ApplyScaleEvilHopHost(assetHost, factor, numFactor, singleFactor, bakeEntityUnproportionalScales, bakeNpcsVilScales, host)
                : ApplyScaleLegacyAsset(assetHost.LegacyAsset, factor, singleFactor, bakeEntityUnproportionalScales, bakeNpcsVilScales, host);

            if (mutated)
            {
                mutatedHosts.Add(assetHost);
                if (notifyPerHost)
                    assetHost.NotifyAssetChanged(false);
            }
        }

        return mutatedHosts;
    }

    private static bool ApplyScaleEvilHopHost(
        AssetHost assetHost,
        Vector3 factor,
        NumVector3 numFactor,
        float singleFactor,
        bool bakeEntityUnproportionalScales,
        bool bakeNpcsVilScales,
        IArchiveHost host)
    {
        EvilAsset evil = assetHost.EvilHopAsset;
        if (evil == null)
            return false;

        if (evil is TriggerAsset trigger)
        {
            if (trigger.Kind != TriggerAsset.Shape.Box)
            {
                trigger.TriggerPosition0 *= numFactor;
                trigger.TriggerPosition1 = new NumVector3(
                    trigger.TriggerPosition1.X * singleFactor,
                    trigger.TriggerPosition1.Y * singleFactor,
                    trigger.TriggerPosition1.Z);
            }
            else
            {
                var p0 = trigger.TriggerPosition0 * numFactor;
                var p1 = trigger.TriggerPosition1 * numFactor;
                trigger.TriggerPosition0 = new NumVector3(
                    MathF.Min(p0.X, p1.X),
                    MathF.Min(p0.Y, p1.Y),
                    MathF.Min(p0.Z, p1.Z));
                trigger.TriggerPosition1 = new NumVector3(
                    MathF.Max(p0.X, p1.X),
                    MathF.Max(p0.Y, p1.Y),
                    MathF.Max(p0.Z, p1.Z));
                trigger.Position *= numFactor;
            }
            return true;
        }

        if (evil is VolumeAsset volume)
        {
            if (volume.Shape == null)
                return false;

            volume.Shape.Center *= numFactor;
            if (volume.Shape is VolumeAsset.Bound.Box box)
            {
                var lower = box.Lower * numFactor;
                var upper = box.Upper * numFactor;
                box.Lower = new NumVector3(
                    MathF.Min(lower.X, upper.X),
                    MathF.Min(lower.Y, upper.Y),
                    MathF.Min(lower.Z, upper.Z));
                box.Upper = new NumVector3(
                    MathF.Max(lower.X, upper.X),
                    MathF.Max(lower.Y, upper.Y),
                    MathF.Max(lower.Z, upper.Z));
            }
            else if (volume.Shape is VolumeAsset.Bound.Sphere sphere)
            {
                sphere.Radius *= singleFactor;
            }
            else if (volume.Shape is VolumeAsset.Bound.Cylinder cylinder)
            {
                cylinder.Radius *= singleFactor;
                cylinder.Height *= factor.Y;
            }
            return true;
        }

        if (evil is MovePointAsset mvpt)
        {
            mvpt.Position *= numFactor;
            if (mvpt.ZoneRadius != -1)
                mvpt.ZoneRadius *= singleFactor;
            if (mvpt.ArenaRadius != -1)
                mvpt.ArenaRadius *= singleFactor;
            return true;
        }

        if (evil is SoundFXAsset sfx)
        {
            sfx.Position *= numFactor;
            sfx.OuterRadius *= singleFactor;
            sfx.InnerRadius *= singleFactor;
            return true;
        }

        if (evil is SoundEffectAsset soundEffect)
        {
            soundEffect.Position *= numFactor;
            return true;
        }

        if (evil is BoulderAsset boulder)
        {
            boulder.Position *= numFactor;
            boulder.Scale *= numFactor;
            boulder.OuterRadius *= singleFactor;
            boulder.InnerRadius *= singleFactor;
            return true;
        }

        if (evil is SoundGroupAsset sgrp)
        {
            sgrp.OuterRadius *= singleFactor;
            sgrp.InnerRadius *= singleFactor;
            return true;
        }

        if (evil is PickupAsset pkup)
        {
            pkup.Position *= numFactor;
            return true;
        }

        if (evil is EvilEntityAsset placeable)
        {
            placeable.Position *= numFactor;

            if (placeable is PlayerAsset or UIAsset or UIFontAsset)
                return true;

            if (placeable is NPCAsset or VillainAsset)
            {
                if (bakeNpcsVilScales)
                    placeable.Physical.ModelId = new AssetId(ApplyBakeScale(assetHost.AssetName, placeable.Physical.ModelId.Value, factor, host));
            }
            else if (factor.X != factor.Y || factor.X != factor.Z || factor.Y != factor.Z)
            {
                if (bakeEntityUnproportionalScales)
                    placeable.Physical.ModelId = new AssetId(ApplyBakeScale(assetHost.AssetName, placeable.Physical.ModelId.Value, factor, host));
            }
            else
            {
                placeable.Scale *= numFactor;
            }
            return true;
        }

        if (evil is DuplicatorAsset dupc)
        {
            if (dupc.Template == null)
                return false;

            dupc.Template.Position *= numFactor;
            return true;
        }

        if (evil is LightAsset light)
        {
            light.Position *= numFactor;
            return true;
        }

        if (evil is ZipLineAsset zlin)
        {
            zlin.Position *= numFactor;
            return true;
        }

        if (evil is RingDynamicAsset ring)
        {
            ring.Physical.Location *= numFactor;
            return true;
        }

        if (evil is EnemySBDynamicAsset enemySb)
        {
            enemySb.Position *= numFactor;
            return true;
        }

        if (evil is EnemyIN2DynamicAsset enemyIn2)
        {
            enemyIn2.Position *= numFactor;
            return true;
        }

        if (evil is EnemyRATSDynamicAsset enemyRats)
        {
            enemyRats.Position *= numFactor;
            return true;
        }

        if (evil is CameraAsset camera)
        {
            camera.Position *= numFactor;
            return true;
        }

        if (evil is MarkerAsset marker)
        {
            marker.Position *= numFactor;
            return true;
        }

        if (evil is PointerDynamicAsset pointer)
        {
            pointer.Position *= numFactor;
            return true;
        }

        if (evil is CameraPresetDynamicAsset camPreset)
        {
            camPreset.Physical.Location *= numFactor;
            return true;
        }

        if (evil is ContextObjectSpringboardDynamicAsset springboard)
        {
            springboard.Physical.Position *= numFactor;
            return true;
        }

        if (evil is FreezableObjectDynamicAsset freezable)
        {
            freezable.Physical.Position *= numFactor;
            return true;
        }

        if (evil is INPickupDynamicAsset inPickup)
        {
            inPickup.Physical.Position *= numFactor;
            return true;
        }

        if (evil is InteractionSwitchLeverDynamicAsset lever)
        {
            lever.Physical.Position *= numFactor;
            return true;
        }

        if (evil is InterestPointerDynamicAsset interestPointer)
        {
            interestPointer.Physical.Position *= numFactor;
            return true;
        }

        if (evil is VentDynamicAsset vent)
        {
            vent.Physical.Location *= numFactor;
            return true;
        }

        if (evil is EffectFlamethrowerDynamicAsset flamethrower)
        {
            flamethrower.Physical.Position *= numFactor;
            return true;
        }

        if (evil is EffectLightDynamicAsset effectLight)
        {
            effectLight.Physical.Center *= numFactor;
            effectLight.Physical.Radius *= singleFactor;
            return true;
        }

        if (evil is EffectLightningDynamicAsset lightning)
        {
            lightning.Physical.StartPosition *= numFactor;
            lightning.Physical.EndPosition *= numFactor;
            return true;
        }

        if (evil is EffectParticleGeneratorDynamicAsset particleGenerator)
        {
            particleGenerator.Physical.Location *= numFactor;
            return true;
        }

        if (evil is EffectRumbleSphericalEmitterDynamicAsset rumble)
        {
            rumble.Physical.Position *= numFactor;
            rumble.Physical.Radius *= singleFactor;
            return true;
        }

        if (evil is EffectScreenWarpDynamicAsset screenWarp)
        {
            screenWarp.Physical.Position *= numFactor;
            screenWarp.Physical.Radius *= singleFactor;
            return true;
        }

        if (evil is EffectSmokeEmitterDynamicAsset smokeEmitter)
        {
            smokeEmitter.Physical.Location *= numFactor;
            return true;
        }

        if (evil is LODTableAsset lodt && singleFactor > 1.0)
        {
            for (int i = 0; i < lodt.Entries.Count; i++)
            {
                lodt.Entries[i].NoRenderDistance *= singleFactor;
                lodt.Entries[i].Lod1Distance *= singleFactor;
                lodt.Entries[i].Lod2Distance *= singleFactor;
                lodt.Entries[i].Lod3Distance *= singleFactor;
            }
            return true;
        }

        if (evil is FlyAsset fly)
        {
            for (int i = 0; i < fly.Keys.Count; i++)
                fly.Keys[i].Position *= numFactor;
            return true;
        }

        if (evil is PayloadAsset payload && assetHost.AssetType == AssetType.JSP)
        {
            byte[] data = payload.GetPayloadBytes();
            if (data.Length == 0)
                return false;

            if (assetHost.AssetKind.IsJspInfo)
            {
                var record = assetHost.ToAssetRecord();
                var legacyJspInfo = AssetService.ConvertRecordToAsset(record, testBuild: false, out _) as AssetJSP_INFO;
                if (legacyJspInfo == null)
                    return false;
                legacyJspInfo.ApplyScale(factor);
                var scaledRecord = AssetService.BuildAssetRecord(legacyJspInfo, assetHost.Platform);
                payload.SetPayloadBytes(scaledRecord.Data);
                return true;
            }
            else
            {
                var tempJsp = new AssetJSP(assetHost.AssetName, AssetType.JSP, data);
                tempJsp.ApplyScale(factor);
                payload.SetPayloadBytes(tempJsp.Data);
                return true;
            }
        }

        return false;
    }

    private static bool ApplyScaleLegacyAsset(
        IndustrialPark.Assets.Asset a,
        Vector3 factor,
        float singleFactor,
        bool bakeEntityUnproportionalScales,
        bool bakeNpcsVilScales,
        IArchiveHost host)
    {
        if (a == null)
            return false;

        if (a is IVolumeAsset volume)
        {
            volume.ApplyScale(factor, singleFactor);
        }
        else if (a is AssetVOLU volu)
        {
            volu.ApplyScale(factor, singleFactor);
        }
        else if (a is AssetMVPT MVPT)
        {
            MVPT.PositionX *= factor.X;
            MVPT.PositionY *= factor.Y;
            MVPT.PositionZ *= factor.Z;

            if (MVPT.ZoneRadius != -1)
                MVPT.ZoneRadius *= singleFactor;
            if (MVPT.ArenaRadius != -1)
                MVPT.ArenaRadius *= singleFactor;
        }
        else if (a is AssetSFX SFX)
        {
            SFX.PositionX *= factor.X;
            SFX.PositionY *= factor.Y;
            SFX.PositionZ *= factor.Z;

            SFX.OuterRadius *= singleFactor;
            SFX.InnerRadius *= singleFactor;
        }
        else if (a is AssetBOUL BOUL)
        {
            BOUL.PositionX *= factor.X;
            BOUL.PositionY *= factor.Y;
            BOUL.PositionZ *= factor.Z;

            BOUL.ScaleX *= factor.X;
            BOUL.ScaleY *= factor.Y;
            BOUL.ScaleZ *= factor.Z;

            BOUL.OuterRadius *= singleFactor;
            BOUL.InnerRadius *= singleFactor;
        }
        else if (a is AssetSGRP SGRP)
        {
            SGRP.OuterRadius *= singleFactor;
            SGRP.InnerRadius *= singleFactor;
        }
        else if (a is AssetPKUP PKUP)
        {
            PKUP.PositionX *= factor.X;
            PKUP.PositionY *= factor.Y;
            PKUP.PositionZ *= factor.Z;
        }
        else if (a is LegacyEntityAsset placeable && !(a is AssetPLYR || a is AssetUI || a is AssetUIFT))
        {
            placeable.PositionX *= factor.X;
            placeable.PositionY *= factor.Y;
            placeable.PositionZ *= factor.Z;

            if (placeable is AssetNPC || placeable is AssetVIL)
            {
                if (bakeNpcsVilScales)
                    placeable.Model = ApplyBakeScale(placeable.assetName, placeable.Model, factor, host);
            }
            else if (factor.X != factor.Y || factor.X != factor.Z || factor.Y != factor.Z)
            {
                if (bakeEntityUnproportionalScales)
                    placeable.Model = ApplyBakeScale(placeable.assetName, placeable.Model, factor, host);
            }
            else
            {
                placeable.ScaleX *= factor.X;
                placeable.ScaleY *= factor.Y;
                placeable.ScaleZ *= factor.Z;
            }
        }
        else if (a is DynaEnemy enemysb)
        {
            enemysb.PositionX *= factor.X;
            enemysb.PositionY *= factor.Y;
            enemysb.PositionZ *= factor.Z;

            //if (bakeNpcsVilScales)
            //    enemysb.Model = ApplyBakeScale(enemysb.Model, factor);
        }
        else if (a is DynaGObjectTrainCar tcar)
        {
            tcar.PositionX *= factor.X;
            tcar.PositionY *= factor.Y;
            tcar.PositionZ *= factor.Z;

            //if (bakeEntityUnproportionalScales)
            //    tcar.Model = ApplyBakeScale(tcar.Model, factor);
        }
        else if (a is IPositionableAsset ica && a is not DynaGObjectTeleport)
        {
            ica.PositionX *= factor.X;
            ica.PositionY *= factor.Y;
            ica.PositionZ *= factor.Z;
        }
        else if (a is AssetJSP jsp)
        {
            jsp.ApplyScale(factor);
        }
        else if (a is AssetJSP_INFO jspinfo)
        {
            jspinfo.ApplyScale(factor);
        }
        else if (a is AssetLODT lodt && singleFactor > 1.0)
        {
            var entries = lodt.Entries;
            for (int i = 0; i < entries.Length; i++)
            {
                entries[i].MaxDistance *= singleFactor;
                entries[i].LOD1_MinDistance *= singleFactor;
                entries[i].LOD2_MinDistance *= singleFactor;
                entries[i].LOD3_MinDistance *= singleFactor;
            }
            lodt.Entries = entries;
        }
        else if (a is AssetFLY fly)
        {
            var entries = fly.Frames;
            for (int i = 0; i < entries.Length; i++)
            {
                entries[i].CameraPosition.X *= factor.X;
                entries[i].CameraPosition.Y *= factor.Y;
                entries[i].CameraPosition.Z *= factor.Z;
            }
            fly.Frames = entries;
        }
        else
        {
            return false;
        }

        return true;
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

    private static bool IsBakeableModelHost(AssetHost candidate)
    {
        if (candidate == null)
            return false;

        if (candidate.IsEvilHopBacked)
            return (candidate.AssetType == AssetType.Model && candidate.EvilHopAsset is PayloadAsset)
                || candidate.EvilHopAsset is ModelInfoAsset;

        return candidate.LegacyAsset is AssetMODL || candidate.LegacyAsset is AssetMINF || candidate.LegacyAsset is IAssetWithModel;
    }

    public static uint ApplyBakeScaleLocal(Archive archive, AssetHost modelHost, Vector3 scale)
    {
        if (!modelHost.IsEvilHopBacked && modelHost.LegacyAsset != null)
            return ApplyBakeScaleLocal(archive, modelHost.LegacyAsset, scale);

        var record = modelHost.ToAssetRecord();
        var newAssetName = record.AssetName + $"_{scale.X:.0###########}_{scale.Y:.0###########}_{scale.Z:.0###########}";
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

    private static void ApplyScaleToModelInfoAsset(ModelInfoAsset minf, Vector3 scale)
    {
        static string VectorToParam(Vector3 v) =>
            string.Format(CultureInfo.InvariantCulture, "{{ {0:.0###########}, {1:.0###########}, {2:.0###########} }}", v.X, v.Y, v.Z);

        static Vector3 ParseScaleVector(string paramValue)
        {
            if (string.IsNullOrWhiteSpace(paramValue))
                return Vector3.One;
            var tokens = paramValue.Trim('{', '}', ' ').Replace(" ", "").Split(',');
            if (tokens.Length < 3)
                return Vector3.One;
            return new Vector3(
                Convert.ToSingle(tokens[0], CultureInfo.InvariantCulture),
                Convert.ToSingle(tokens[1], CultureInfo.InvariantCulture),
                Convert.ToSingle(tokens[2], CultureInfo.InvariantCulture));
        }

        uint scaleHash = (uint)EMinfParamType.ScaleModel;
        for (int i = 0; i < minf.Parameters.Count; i++)
        {
            if ((uint)minf.Parameters[i].HashId == scaleHash)
            {
                Vector3 prev = ParseScaleVector(minf.Parameters[i].Value);
                minf.Parameters[i].Value = VectorToParam(new Vector3(prev.X * scale.X, prev.Y * scale.Y, prev.Z * scale.Z));
                return;
            }
        }

        minf.Parameters.Add(new ModelInfoParameter
        {
            HashId = scaleHash,
            Value = VectorToParam(scale)
        });
    }

    public static uint ApplyBakeScaleLocal(Archive archive, IndustrialPark.Assets.Asset model, Vector3 scale)
    {
        var record = AssetService.BuildAssetRecord(model, archive.Platform);
        var newAssetName = record.AssetName + $"_{scale.X:.0###########}_{scale.Y:.0###########}_{scale.Z:.0###########}";
        var newAssetId = AssetRecord.BKDRHash(newAssetName);

        if (!archive.ContainsAsset(newAssetId))
        {
            record = record with
            {
                AssetName = newAssetName,
                AssetID = newAssetId
            };

            var layerIndex = archive.GetLayerFromAssetID(model.assetID);

            var newHost = archive.AddNewAssetHost(record, layerIndex);
            if (newHost.IsEvilHopBacked && newHost.TryGetEvilHopAsset(out ModelInfoAsset evilMinf))
            {
                ApplyScaleToModelInfoAsset(evilMinf, scale);
                newHost.NotifyAssetChanged(false);
            }
            else if (newHost.LegacyAsset is AssetMODL modl)
                modl.ApplyScale(scale);
            else if (newHost.LegacyAsset is AssetMINF minf)
                minf.ApplyScale(scale);
            else if (newHost.LegacyAsset is IAssetWithModel withModel)
                withModel.ApplyScale(scale);
        }

        return newAssetId;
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
        var newAssetName = record.AssetName + $"_{MathUtil.RadiansToDegrees(yaw):.0###########}_{MathUtil.RadiansToDegrees(pitch):.0###########}_{MathUtil.RadiansToDegrees(roll):.0###########}";
        var newAssetId = AssetRecord.BKDRHash(newAssetName);

        if (!archive.ContainsAsset(newAssetId))
        {
            record = record with
            {
                AssetName = newAssetName,
                AssetID = newAssetId
            };

            var layerIndex = archive.GetLayerFromAssetID(model.assetID);

            var newModel = (AssetMODL)archive.AddNewAsset(record, layerIndex);
            newModel.ApplyRotation(yaw, pitch, roll);
        }

        return newAssetId;
    }
}
