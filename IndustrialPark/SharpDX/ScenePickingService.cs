using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;

namespace IndustrialPark;

internal static class ScenePickingService
{
    public static Vector3 GetRayIntersectionPosition(AssetRenderer owner, SharpRenderer renderer, Ray ray, uint assetIdSkip = 0)
    {
        if (!PickingMath.TryNormalizeRay(ray, out Ray normalizedRay))
            return ray.Position + Vector3.Normalize(ray.Direction) * 3f;

        float? smallestDistance = null;

        foreach (IAssetPickAdapter pickAdapter in owner.GetPickAdaptersSnapshot())
            CheckRayIntersection(pickAdapter, renderer, normalizedRay, assetIdSkip, ref smallestDistance);

        foreach (AssetJSP jsp in owner.GetRenderableJSPsSnapshot())
            CheckRayIntersection(owner.GetJspRenderAdapter(jsp), renderer, normalizedRay, assetIdSkip, ref smallestDistance);

        return normalizedRay.Position + normalizedRay.Direction * (smallestDistance ?? 3f);
    }

    private static void CheckRayIntersection(IAssetPickAdapter adapter, SharpRenderer renderer, Ray normalizedRay, uint assetIdSkip, ref float? smallestDistance)
    {
        if (adapter.AssetID == assetIdSkip)
            return;

        BoundingBox box = adapter.GetPickingBoundingBox(renderer);
        if (PickingMath.CanPruneBoundingBox(normalizedRay, in box, smallestDistance))
            return;

        try
        {
            float? distance = adapter.GetIntersectionPosition(renderer, normalizedRay);
            if (distance != null && (smallestDistance == null || distance < smallestDistance))
                smallestDistance = distance;
        }
        catch { }
    }

    public static IPositionableAsset GetClickedAsset(AssetRenderer owner, SharpRenderer renderer, Ray ray, bool? selectionFilter)
    {
        if (!PickingMath.TryNormalizeRay(ray, out Ray normalizedRay))
            return null;

        bool isDrawingUI = renderer.isDrawingUI;
        float smallestDistance = PickingMath.GetMaxPickDistance(isDrawingUI, renderer.Camera.FarPlane);
        IPositionableAsset resultAsset = null;

        foreach (IAssetPickAdapter pickAdapter in owner.GetPickAdaptersSnapshot())
        {
            if (pickAdapter.TargetAsset is not IPositionableAsset asset)
                continue;
            if (isDrawingUI && !pickAdapter.IsUIAsset)
                continue;
            if (selectionFilter.HasValue && selectionFilter.Value != pickAdapter.IsSelected)
                continue;

            BoundingBox box = pickAdapter.GetPickingBoundingBox(renderer);
            if (PickingMath.CanPruneBoundingBox(normalizedRay, in box, smallestDistance))
                continue;

            if (pickAdapter.GetIntersectionPosition(renderer, normalizedRay) is float distance && distance < smallestDistance)
            {
                smallestDistance = distance;
                resultAsset = asset;
            }
        }

        return resultAsset;
    }

    public static uint? GetClickedAssetID(AssetRenderer owner, SharpRenderer renderer, Ray ray, bool? selectionFilter)
    {
        if (!PickingMath.TryNormalizeRay(ray, out Ray normalizedRay))
            return null;

        bool isDrawingUI = renderer?.isDrawingUI ?? false;
        float smallestDistance = PickingMath.GetMaxPickDistance(isDrawingUI, renderer?.Camera?.FarPlane ?? 10000f);
        uint? resultAssetID = null;

        foreach (IAssetPickAdapter pickAdapter in owner.GetPickAdaptersSnapshot())
        {
            if (isDrawingUI && !pickAdapter.IsUIAsset)
                continue;
            if (selectionFilter.HasValue && selectionFilter.Value != pickAdapter.IsSelected)
                continue;

            BoundingBox box = pickAdapter.GetPickingBoundingBox(renderer);
            if (PickingMath.CanPruneBoundingBox(normalizedRay, in box, smallestDistance))
                continue;

            if (pickAdapter.GetIntersectionPosition(renderer, normalizedRay) is float distance && distance < smallestDistance)
            {
                smallestDistance = distance;
                resultAssetID = pickAdapter.AssetID;
            }
        }

        return resultAssetID;
    }

    public static bool TryGetClickedHost(AssetRenderer owner, SharpRenderer renderer, Ray ray, bool? selectionFilter, out uint assetId, out AssetHost host) =>
        TryGetClickedHost(owner, renderer, ray, selectionFilter, out assetId, out host, out _);

    public static bool TryGetClickedHost(AssetRenderer owner, SharpRenderer renderer, Ray ray, bool? selectionFilter, out uint assetId, out AssetHost host, out Asset legacyAsset)
    {
        assetId = 0;
        host = null;
        legacyAsset = null;

        if (!PickingMath.TryNormalizeRay(ray, out Ray normalizedRay))
            return false;

        bool isDrawingUI = renderer?.isDrawingUI ?? false;
        float smallestDistance = PickingMath.GetMaxPickDistance(isDrawingUI, renderer?.Camera?.FarPlane ?? 10000f);
        bool found = false;

        foreach (IAssetPickAdapter pickAdapter in owner.GetPickAdaptersSnapshot())
        {
            if (pickAdapter.TargetAsset is not AssetHost &&
                pickAdapter.TargetAsset is not Asset &&
                pickAdapter.TargetAsset is not IPositionableAsset)
                continue;
            if (isDrawingUI && !pickAdapter.IsUIAsset)
                continue;
            if (selectionFilter.HasValue && selectionFilter.Value != pickAdapter.IsSelected)
                continue;

            BoundingBox box = pickAdapter.GetPickingBoundingBox(renderer);
            if (PickingMath.CanPruneBoundingBox(normalizedRay, in box, smallestDistance))
                continue;

            if (pickAdapter.GetIntersectionPosition(renderer, normalizedRay) is float distance && distance < smallestDistance)
            {
                smallestDistance = distance;
                assetId = pickAdapter.AssetID;
                host = pickAdapter.TargetAsset as AssetHost;
                legacyAsset = pickAdapter.TargetAsset as Asset;
                found = true;
            }
        }

        return found;
    }
}
