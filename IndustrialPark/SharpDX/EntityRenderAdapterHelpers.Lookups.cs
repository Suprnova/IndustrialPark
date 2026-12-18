using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System.Collections.Generic;
using System.Collections.Immutable;

namespace IndustrialPark;

public static partial class EntityRenderAdapterHelpers
{
    public static bool TryResolveDriverEntity(IArchiveContext context, uint driverId, out DriverEntityReference driver)
    {
        driver = default;
        if (context == null || driverId == 0)
            return false;

        if (context.TryGetHost(driverId, out AssetHost host) && host != null)
        {
            if (host.IsEvilHopBacked && host.EvilHopAsset is EvilHop.Assets.EntityAsset evilEntity)
            {
                driver = new DriverEntityReference(
                    host.AssetID,
                    new Vector3(evilEntity.Position.X, evilEntity.Position.Y, evilEntity.Position.Z),
                    evilHopHost: host,
                    evilHopEntity: evilEntity);
                return true;
            }

            if (!host.IsEvilHopBacked && host.LegacyAsset is IndustrialPark.Assets.EntityAsset legacyFromHost)
            {
                driver = new DriverEntityReference(
                    legacyFromHost.assetID,
                    legacyFromHost.PositionVector,
                    legacyEntity: legacyFromHost);
                return true;
            }
        }

        if (context.TryGetAsset<IndustrialPark.Assets.EntityAsset>(driverId, out var legacyEntity) && legacyEntity != null)
        {
            driver = new DriverEntityReference(
                legacyEntity.assetID,
                legacyEntity.PositionVector,
                legacyEntity: legacyEntity);
            return true;
        }

        return false;
    }

    public static bool TryResolveSurfaceUvSpeed(IArchiveContext context, uint surfaceId, out Vector3 uvTransSpeed)
    {
        uvTransSpeed = Vector3.Zero;
        if (context == null || surfaceId == 0)
            return false;

        if (context.TryGetHost(surfaceId, out AssetHost host) && host != null)
        {
            if (host.IsEvilHopBacked && host.EvilHopAsset is SurfaceAsset evilSurf)
            {
                if (!evilSurf.Uvfxs.IsDefaultOrEmpty && evilSurf.Uvfxs[0] != null)
                {
                    var speed = evilSurf.Uvfxs[0].TranslationSpeed;
                    uvTransSpeed = new Vector3(speed.X, speed.Y, speed.Z);
                }
                return true;
            }

            if (!host.IsEvilHopBacked && host.LegacyAsset is AssetSURF legacyFromHost)
            {
                uvTransSpeed = new Vector3(
                    legacyFromHost.zSurfUVFX.TransSpeed_X,
                    legacyFromHost.zSurfUVFX.TransSpeed_Y,
                    legacyFromHost.zSurfUVFX.TransSpeed_Z);
                return true;
            }
        }

        if (context.TryGetAsset<AssetSURF>(surfaceId, out var legacySurf) && legacySurf != null)
        {
            uvTransSpeed = new Vector3(
                legacySurf.zSurfUVFX.TransSpeed_X,
                legacySurf.zSurfUVFX.TransSpeed_Y,
                legacySurf.zSurfUVFX.TransSpeed_Z);
            return true;
        }

        return false;
    }

    public static bool TryResolveMovePointWithRadius(
        IArchiveContext context,
        uint movePointId,
        out Vector3 position,
        out float zoneRadius)
    {
        position = Vector3.Zero;
        zoneRadius = 0f;
        if (context == null || movePointId == 0)
            return false;

        var visited = new HashSet<uint>();
        return TryResolveMovePointWithRadiusCore(context, movePointId, visited, out position, out zoneRadius);
    }

    private static bool TryResolveMovePointWithRadiusCore(
        IArchiveContext context,
        uint movePointId,
        HashSet<uint> visited,
        out Vector3 position,
        out float zoneRadius)
    {
        position = Vector3.Zero;
        zoneRadius = 0f;
        if (movePointId == 0 || !visited.Add(movePointId))
            return false;

        if (context.TryGetHost(movePointId, out AssetHost host) && host != null)
        {
            if (host.IsEvilHopBacked && host.EvilHopAsset is MovePointAsset evilMvpt)
            {
                if (evilMvpt.ZoneRadius != -1f)
                {
                    position = new Vector3(evilMvpt.Position.X, evilMvpt.Position.Y, evilMvpt.Position.Z);
                    zoneRadius = evilMvpt.ZoneRadius;
                    return true;
                }

                if (evilMvpt.SiblingIds != null)
                {
                    foreach (var siblingId in evilMvpt.SiblingIds)
                    {
                        if (TryResolveMovePointWithRadiusCore(context, siblingId.Value, visited, out position, out zoneRadius))
                            return true;
                    }
                }
                return false;
            }

            if (!host.IsEvilHopBacked && host.LegacyAsset is AssetMVPT legacyFromHost)
            {
                if (legacyFromHost.ZoneRadius != -1f)
                {
                    position = new Vector3(legacyFromHost.PositionX, legacyFromHost.PositionY, legacyFromHost.PositionZ);
                    zoneRadius = legacyFromHost.ZoneRadius;
                    return true;
                }

                if (legacyFromHost.NextMovePoints != null)
                {
                    foreach (AssetID nextId in legacyFromHost.NextMovePoints)
                    {
                        if (TryResolveMovePointWithRadiusCore(context, nextId, visited, out position, out zoneRadius))
                            return true;
                    }
                }
                return false;
            }
        }

        if (context.TryGetAsset<AssetMVPT>(movePointId, out var legacyMvpt) && legacyMvpt != null)
        {
            if (legacyMvpt.ZoneRadius != -1f)
            {
                position = new Vector3(legacyMvpt.PositionX, legacyMvpt.PositionY, legacyMvpt.PositionZ);
                zoneRadius = legacyMvpt.ZoneRadius;
                return true;
            }

            if (legacyMvpt.NextMovePoints != null)
            {
                foreach (AssetID nextId in legacyMvpt.NextMovePoints)
                {
                    if (TryResolveMovePointWithRadiusCore(context, nextId, visited, out position, out zoneRadius))
                        return true;
                }
            }
        }

        return false;
    }

    public static bool TryResolveText(IArchiveContext context, uint textId, out string text)
    {
        text = null;
        if (context == null || textId == 0)
            return false;

        if (context.TryGetHost(textId, out AssetHost host) && host != null)
        {
            if (host.IsEvilHopBacked && host.EvilHopAsset is TextAsset evilText)
            {
                text = evilText.Text;
                return true;
            }

            if (!host.IsEvilHopBacked && host.LegacyAsset is AssetTEXT legacyFromHost)
            {
                text = legacyFromHost.Text;
                return true;
            }
        }

        if (context.TryGetAsset<AssetTEXT>(textId, out var legacyText) && legacyText != null)
        {
            text = legacyText.Text;
            return true;
        }

        return false;
    }

    internal static bool IsEvilHopLinkParamNonZero(ImmutableArray<Parameter> parameters, int index)
    {
        if (parameters.IsDefault || index < 0 || index >= parameters.Length)
            return false;

        return parameters[index] switch
        {
            FloatParameter fp => fp.Value != 0f,
            IntParameter ip => ip.Value != 0,
            AssetIdParameter ap => ap.Value.Value != 0,
            RawParameter rp when !rp.Bytes.IsDefault && rp.Bytes.Length == 4 =>
                (rp.Bytes[0] | rp.Bytes[1] | rp.Bytes[2] | rp.Bytes[3]) != 0,
            _ => false
        };
    }
}
