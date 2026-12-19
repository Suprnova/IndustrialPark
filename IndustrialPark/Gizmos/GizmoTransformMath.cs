using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using Asset = IndustrialPark.Assets.Asset;

namespace IndustrialPark.Gizmos;

internal interface IDeduplicatingAssetHostCollection : ICollection<AssetHost>
{
}

public static class GizmoTransformMath
{
    private const float MinClipW = 1e-4f;
    private const float MinProjectedDirectionLengthSq = 1e-12f;

    public static float ProjectScreenDeltaOntoAxis(
        Vector3 origin,
        Vector3 worldAxis,
        Matrix viewProjection,
        int deltaX,
        int deltaY)
    {
        Vector4 clip1 = Vector3.Transform(origin, viewProjection);
        Vector4 clip2 = Vector3.Transform(origin + worldAxis, viewProjection);

        if (!float.IsFinite(clip1.X) || !float.IsFinite(clip1.Y) || !float.IsFinite(clip1.W) ||
            !float.IsFinite(clip2.X) || !float.IsFinite(clip2.Y) || !float.IsFinite(clip2.W))
            return 0f;

        if (clip1.W <= MinClipW && clip2.W <= MinClipW)
            return 0f;

        if (clip1.W > MinClipW && clip2.W <= MinClipW)
        {
            float targetW = clip1.W * 0.5f;
            float t = (clip1.W - targetW) / (clip1.W - clip2.W);
            clip2 = Vector4.Lerp(clip1, clip2, t);
        }
        else if (clip1.W <= MinClipW && clip2.W > MinClipW)
        {
            float targetW = clip2.W * 0.5f;
            float t = (targetW - clip1.W) / (clip2.W - clip1.W);
            clip1 = Vector4.Lerp(clip1, clip2, t);
        }

        float invW1 = 1f / clip1.W;
        float invW2 = 1f / clip2.W;
        float dx = clip2.X * invW2 - clip1.X * invW1;
        float dy = clip2.Y * invW2 - clip1.Y * invW1;
        float lenSq = dx * dx + dy * dy;

        if (!float.IsFinite(lenSq) || lenSq <= MinProjectedDirectionLengthSq)
            return 0f;

        float invLen = 1f / MathF.Sqrt(lenSq);
        float result = deltaX * (dx * invLen) - deltaY * (dy * invLen);
        return float.IsFinite(result) ? result : 0f;
    }

    public static void CollectReferencedTransformAssets(
        IEnumerable<Asset> assets,
        IReadOnlySet<uint> movedAssetIDs,
        IReadOnlySet<uint> movedMarkerIDs,
        ICollection<Asset> destination)
    {
        if (assets == null || destination == null || movedAssetIDs == null || movedAssetIDs.Count == 0)
            return;

        bool hasMovedMarkers = movedMarkerIDs != null && movedMarkerIDs.Count > 0;

        foreach (var asset in assets)
        {
            if (asset is AssetSFX sfx)
            {
                if (sfx.UseAttach && movedAssetIDs.Contains(sfx.Attach))
                    destination.Add(sfx);
            }
            else if (hasMovedMarkers && asset is DynaGObjectTeleport teleport)
            {
                if (movedMarkerIDs.Contains(teleport.Marker))
                    destination.Add(teleport);
            }
        }
    }

    public static void CollectReferencedTransformHosts(
        IEnumerable<AssetHost> hosts,
        IReadOnlySet<uint> movedAssetIDs,
        IReadOnlySet<uint> movedMarkerIDs,
        ICollection<AssetHost> destination)
    {
        if (hosts == null || destination == null || movedAssetIDs == null || movedAssetIDs.Count == 0)
            return;

        bool hasMovedMarkers = movedMarkerIDs != null && movedMarkerIDs.Count > 0;
        HashSet<AssetHost> seen = destination is ISet<AssetHost> or IDeduplicatingAssetHostCollection
            ? null
            : destination.Count > 0
                ? new HashSet<AssetHost>(destination, ReferenceEqualityComparer.Instance)
                : new HashSet<AssetHost>(ReferenceEqualityComparer.Instance);

        void AddUnique(AssetHost host)
        {
            if (seen == null || seen.Add(host))
                destination.Add(host);
        }

        foreach (var host in hosts)
        {
            if (host == null)
                continue;

            if (host.IsEvilHopBacked)
            {
                if (host.EvilHopAsset is SoundFXAsset evilSfx)
                {
                    if (evilSfx.Positional && evilSfx.PlayFromEntity && movedAssetIDs.Contains(evilSfx.AttachId.Value))
                        AddUnique(host);
                }
                else if (hasMovedMarkers && host.EvilHopAsset is TeleportDynamicAsset evilTeleport)
                {
                    if (movedMarkerIDs.Contains(evilTeleport.MarkerId.Value))
                        AddUnique(host);
                }
            }
            else if (host.LegacyAsset is AssetSFX sfx)
            {
                if (sfx.UseAttach && movedAssetIDs.Contains(sfx.Attach))
                    AddUnique(host);
            }
            else if (hasMovedMarkers && host.LegacyAsset is DynaGObjectTeleport teleport)
            {
                if (movedMarkerIDs.Contains(teleport.Marker))
                    AddUnique(host);
            }
        }
    }

    public static Vector3 AccumulateAxisDistance(Vector3 totalDistanceMoved, GizmoType gizmoType, float delta)
    {
        switch (gizmoType)
        {
            case GizmoType.X:
            case GizmoType.MinX:
            case GizmoType.ScaleX:
            case GizmoType.Yaw:
                totalDistanceMoved.X += delta;
                break;
            case GizmoType.Y:
            case GizmoType.MinY:
            case GizmoType.ScaleY:
            case GizmoType.Pitch:
                totalDistanceMoved.Y += delta;
                break;
            case GizmoType.Z:
            case GizmoType.MinZ:
            case GizmoType.ScaleZ:
            case GizmoType.Roll:
                totalDistanceMoved.Z += delta;
                break;
            case GizmoType.ScaleAll:
                totalDistanceMoved += delta;
                break;
        }

        return totalDistanceMoved;
    }

    public static float GetAxisComponent(Vector3 totalDistanceMoved, GizmoType gizmoType) => gizmoType switch
    {
        GizmoType.X or GizmoType.MinX or GizmoType.ScaleX or GizmoType.Yaw or GizmoType.ScaleAll => totalDistanceMoved.X,
        GizmoType.Y or GizmoType.MinY or GizmoType.ScaleY or GizmoType.Pitch => totalDistanceMoved.Y,
        _ => totalDistanceMoved.Z
    };

    /// <summary>
    /// Rounds a value to the nearest specified increment.
    /// Useful for snapping an arbitrary rotation value.
    /// </summary>
    public static float SnapToIncrement(float value, float increment = 15.0f) =>
        RoundToNearest(value, increment);

    public static float SnapToGrid(float value, GizmoType gizmo, Vector3 grid) => gizmo switch
    {
        GizmoType.X or GizmoType.MinX or GizmoType.ScaleX => RoundToNearest(value, grid.X),
        GizmoType.Y or GizmoType.MinY or GizmoType.ScaleY => RoundToNearest(value, grid.Y),
        GizmoType.Z or GizmoType.MinZ or GizmoType.ScaleZ => RoundToNearest(value, grid.Z),
        _ => 0f
    };

    public static float RoundToNearest(float n, float x)
    {
        if (!float.IsFinite(n))
            return 0f;

        if (!float.IsFinite(x) || x <= 0f)
            return n;

        float snapped = (float)Math.Round(n / x) * x;
        return float.IsFinite(snapped) ? snapped : n;
    }
}
