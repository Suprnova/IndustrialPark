using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using LegacyEntityAsset = IndustrialPark.Assets.EntityAsset;

namespace IndustrialPark.Archives;

public sealed class LegacyAssetScaleAdapter
{
    public static LegacyAssetScaleAdapter Default { get; } = new LegacyAssetScaleAdapter();

    public bool IsScalable(Archive archive, Asset asset)
    {
        if (asset == null)
            return false;

        return asset is IPositionableAsset ||
            asset is AssetSGRP ||
            (archive.Game == GameVersion.BFBB && asset is AssetJSP) ||
            (archive.Game == GameVersion.BFBB && asset is AssetJSP_INFO) ||
            asset is AssetLODT ||
            asset is AssetFLY;
    }

    public bool ApplyScale(
        Asset a,
        Vector3 factor,
        float singleFactor,
        bool bakeEntityUnproportionalScales,
        bool bakeNpcsVilScales,
        IArchiveHost host,
        Func<uint, uint, uint> resolveBakedModelId = null,
        IReadOnlyDictionary<uint, byte[]> scaledJspPayloads = null)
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
                    placeable.Model = resolveBakedModelId != null
                        ? resolveBakedModelId(placeable.assetID, placeable.Model)
                        : ArchiveModelBakeService.ApplyBakeScale(placeable.assetName, placeable.Model, factor, host);
            }
            else if (factor.X != factor.Y || factor.X != factor.Z || factor.Y != factor.Z)
            {
                if (bakeEntityUnproportionalScales)
                    placeable.Model = resolveBakedModelId != null
                        ? resolveBakedModelId(placeable.assetID, placeable.Model)
                        : ArchiveModelBakeService.ApplyBakeScale(placeable.assetName, placeable.Model, factor, host);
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
        }
        else if (a is DynaGObjectTrainCar tcar)
        {
            tcar.PositionX *= factor.X;
            tcar.PositionY *= factor.Y;
            tcar.PositionZ *= factor.Z;
        }
        else if (a is IPositionableAsset ica && a is not DynaGObjectTeleport)
        {
            ica.PositionX *= factor.X;
            ica.PositionY *= factor.Y;
            ica.PositionZ *= factor.Z;
        }
        else if (a is AssetJSP jsp)
        {
            if (scaledJspPayloads != null && scaledJspPayloads.TryGetValue(jsp.assetID, out byte[] preScaledData))
                jsp.Data = preScaledData;
            else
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
}
