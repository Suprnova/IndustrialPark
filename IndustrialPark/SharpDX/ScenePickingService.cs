using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Immutable;

namespace IndustrialPark;

internal static class ScenePickingService
{
    private readonly struct PickCandidate : IComparable<PickCandidate>
    {
        public readonly IAssetPickAdapter Adapter;
        public readonly float BoxDistance;
        public readonly int Order;
        public readonly bool BoxChecked;

        public PickCandidate(IAssetPickAdapter adapter, float boxDistance, int order, bool boxChecked)
        {
            Adapter = adapter;
            BoxDistance = boxDistance;
            Order = order;
            BoxChecked = boxChecked;
        }

        public int CompareTo(PickCandidate other)
        {
            int cmp = BoxDistance.CompareTo(other.BoxDistance);
            return cmp != 0 ? cmp : Order.CompareTo(other.Order);
        }
    }

    [ThreadStatic]
    private static PickCandidate[] s_candidateBuffer;

    private static PickCandidate[] AcquireScratchBuffer(int minCapacity)
    {
        PickCandidate[] buffer = s_candidateBuffer;
        s_candidateBuffer = null;
        if (buffer != null && buffer.Length >= minCapacity)
            return buffer;

        return new PickCandidate[Math.Max(minCapacity, 16)];
    }

    private static void ReleaseScratchBuffer(PickCandidate[] buffer, int count)
    {
        if (buffer == null)
            return;

        if (count > 0)
            Array.Clear(buffer, 0, count);

        if (s_candidateBuffer == null || buffer.Length > s_candidateBuffer.Length)
            s_candidateBuffer = buffer;
    }

    private static bool TryGetCandidateBoxDistance(
        Ray normalizedRay,
        in BoundingBox box,
        float? maxDistance,
        out float boxDistance,
        out bool boxChecked)
    {
        if (!PickingMath.IsValidBoundingBox(in box))
        {
            boxDistance = float.NegativeInfinity;
            boxChecked = false;
            return true;
        }

        BoundingBox localBox = box;
        if (!normalizedRay.Intersects(ref localBox, out boxDistance))
        {
            boxChecked = false;
            return false;
        }

        if (maxDistance.HasValue && boxDistance >= maxDistance.Value)
        {
            boxChecked = false;
            return false;
        }

        boxChecked = true;
        return true;
    }

    public static Vector3 GetRayIntersectionPosition(AssetRenderer owner, SharpRenderer renderer, Ray ray, uint assetIdSkip = 0)
    {
        if (!PickingMath.TryNormalizeRay(ray, out Ray normalizedRay))
            return ray.Position + Vector3.Normalize(ray.Direction) * 3f;

        ImmutableArray<IAssetPickAdapter> pickAdapters = owner.GetPickAdaptersSnapshot();
        ImmutableArray<JspRenderAdapter> jspAdapters = owner.GetJspRenderAdaptersSnapshot();
        int maxCount = pickAdapters.Length + jspAdapters.Length;
        if (maxCount == 0)
            return normalizedRay.Position + normalizedRay.Direction * 3f;

        float? smallestDistance = null;
        PickCandidate[] buffer = AcquireScratchBuffer(maxCount);
        int count = 0;
        int order = 0;
        try
        {
            for (int i = 0; i < pickAdapters.Length; i++)
            {
                IAssetPickAdapter pickAdapter = pickAdapters[i];
                if (pickAdapter.AssetID == assetIdSkip)
                    continue;

                BoundingBox box = pickAdapter.GetPickingBoundingBox(renderer);
                if (TryGetCandidateBoxDistance(normalizedRay, in box, maxDistance: null, out float boxDistance, out bool boxChecked))
                    buffer[count++] = new PickCandidate(pickAdapter, boxDistance, order++, boxChecked);
            }

            for (int i = 0; i < jspAdapters.Length; i++)
            {
                JspRenderAdapter jspAdapter = jspAdapters[i];
                if (jspAdapter.AssetID == assetIdSkip)
                    continue;

                BoundingBox box = jspAdapter.GetPickingBoundingBox(renderer);
                if (TryGetCandidateBoxDistance(normalizedRay, in box, maxDistance: null, out float boxDistance, out bool boxChecked))
                    buffer[count++] = new PickCandidate(jspAdapter, boxDistance, order++, boxChecked);
            }

            if (count > 1)
                buffer.AsSpan(0, count).Sort();

            for (int i = 0; i < count; i++)
            {
                ref readonly PickCandidate candidate = ref buffer[i];
                if (smallestDistance.HasValue && candidate.BoxDistance >= smallestDistance.Value)
                    break;

                try
                {
                    float? distance = candidate.BoxChecked
                        ? candidate.Adapter.GetIntersectionPositionAfterBoxCheck(renderer, normalizedRay)
                        : candidate.Adapter.GetIntersectionPosition(renderer, normalizedRay);
                    if (distance != null && (smallestDistance == null || distance < smallestDistance))
                        smallestDistance = distance;
                }
                catch { }
            }
        }
        finally
        {
            ReleaseScratchBuffer(buffer, count);
        }

        return normalizedRay.Position + normalizedRay.Direction * (smallestDistance ?? 3f);
    }

    public static IPositionableAsset GetClickedAsset(AssetRenderer owner, SharpRenderer renderer, Ray ray, bool? selectionFilter)
    {
        if (!PickingMath.TryNormalizeRay(ray, out Ray normalizedRay))
            return null;

        ImmutableArray<IAssetPickAdapter> pickAdapters = owner.GetPickAdaptersSnapshot();
        if (pickAdapters.IsEmpty)
            return null;

        bool isDrawingUI = renderer.isDrawingUI;
        float smallestDistance = PickingMath.GetMaxPickDistance(isDrawingUI, renderer.Camera.FarPlane);
        IPositionableAsset resultAsset = null;
        int bestOrder = int.MaxValue;

        PickCandidate[] buffer = AcquireScratchBuffer(pickAdapters.Length);
        int count = 0;
        int order = 0;
        try
        {
            for (int i = 0; i < pickAdapters.Length; i++)
            {
                IAssetPickAdapter pickAdapter = pickAdapters[i];
                if (pickAdapter.TargetAsset is not IPositionableAsset)
                    continue;
                if (isDrawingUI && !pickAdapter.IsUIAsset)
                    continue;
                if (selectionFilter.HasValue && selectionFilter.Value != pickAdapter.IsSelected)
                    continue;

                BoundingBox box = pickAdapter.GetPickingBoundingBox(renderer);
                if (TryGetCandidateBoxDistance(normalizedRay, in box, smallestDistance, out float boxDistance, out bool boxChecked))
                    buffer[count++] = new PickCandidate(pickAdapter, boxDistance, order++, boxChecked);
            }

            if (count > 1)
                buffer.AsSpan(0, count).Sort();

            for (int i = 0; i < count; i++)
            {
                ref readonly PickCandidate candidate = ref buffer[i];
                if (candidate.BoxDistance >= smallestDistance)
                    break;

                float? hit = candidate.BoxChecked
                    ? candidate.Adapter.GetIntersectionPositionAfterBoxCheck(renderer, normalizedRay)
                    : candidate.Adapter.GetIntersectionPosition(renderer, normalizedRay);
                if (hit is float distance &&
                    (distance < smallestDistance || (bestOrder != int.MaxValue && distance == smallestDistance && candidate.Order < bestOrder)))
                {
                    smallestDistance = distance;
                    bestOrder = candidate.Order;
                    resultAsset = (IPositionableAsset)candidate.Adapter.TargetAsset;
                }
            }
        }
        finally
        {
            ReleaseScratchBuffer(buffer, count);
        }

        return resultAsset;
    }

    public static uint? GetClickedAssetID(AssetRenderer owner, SharpRenderer renderer, Ray ray, bool? selectionFilter)
    {
        if (!PickingMath.TryNormalizeRay(ray, out Ray normalizedRay))
            return null;

        ImmutableArray<IAssetPickAdapter> pickAdapters = owner.GetPickAdaptersSnapshot();
        if (pickAdapters.IsEmpty)
            return null;

        bool isDrawingUI = renderer?.isDrawingUI ?? false;
        float smallestDistance = PickingMath.GetMaxPickDistance(isDrawingUI, renderer?.Camera?.FarPlane ?? 10000f);
        uint? resultAssetID = null;
        int bestOrder = int.MaxValue;

        PickCandidate[] buffer = AcquireScratchBuffer(pickAdapters.Length);
        int count = 0;
        int order = 0;
        try
        {
            for (int i = 0; i < pickAdapters.Length; i++)
            {
                IAssetPickAdapter pickAdapter = pickAdapters[i];
                if (isDrawingUI && !pickAdapter.IsUIAsset)
                    continue;
                if (selectionFilter.HasValue && selectionFilter.Value != pickAdapter.IsSelected)
                    continue;

                BoundingBox box = pickAdapter.GetPickingBoundingBox(renderer);
                if (TryGetCandidateBoxDistance(normalizedRay, in box, smallestDistance, out float boxDistance, out bool boxChecked))
                    buffer[count++] = new PickCandidate(pickAdapter, boxDistance, order++, boxChecked);
            }

            if (count > 1)
                buffer.AsSpan(0, count).Sort();

            for (int i = 0; i < count; i++)
            {
                ref readonly PickCandidate candidate = ref buffer[i];
                if (candidate.BoxDistance >= smallestDistance)
                    break;

                float? hit = candidate.BoxChecked
                    ? candidate.Adapter.GetIntersectionPositionAfterBoxCheck(renderer, normalizedRay)
                    : candidate.Adapter.GetIntersectionPosition(renderer, normalizedRay);
                if (hit is float distance &&
                    (distance < smallestDistance || (bestOrder != int.MaxValue && distance == smallestDistance && candidate.Order < bestOrder)))
                {
                    smallestDistance = distance;
                    bestOrder = candidate.Order;
                    resultAssetID = candidate.Adapter.AssetID;
                }
            }
        }
        finally
        {
            ReleaseScratchBuffer(buffer, count);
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

        ImmutableArray<IAssetPickAdapter> pickAdapters = owner.GetPickAdaptersSnapshot();
        if (pickAdapters.IsEmpty)
            return false;

        bool isDrawingUI = renderer?.isDrawingUI ?? false;
        float smallestDistance = PickingMath.GetMaxPickDistance(isDrawingUI, renderer?.Camera?.FarPlane ?? 10000f);
        bool found = false;
        int bestOrder = int.MaxValue;

        PickCandidate[] buffer = AcquireScratchBuffer(pickAdapters.Length);
        int count = 0;
        int order = 0;
        try
        {
            for (int i = 0; i < pickAdapters.Length; i++)
            {
                IAssetPickAdapter pickAdapter = pickAdapters[i];
                if (pickAdapter.TargetAsset is not AssetHost &&
                    pickAdapter.TargetAsset is not Asset &&
                    pickAdapter.TargetAsset is not IPositionableAsset)
                    continue;
                if (isDrawingUI && !pickAdapter.IsUIAsset)
                    continue;
                if (selectionFilter.HasValue && selectionFilter.Value != pickAdapter.IsSelected)
                    continue;

                BoundingBox box = pickAdapter.GetPickingBoundingBox(renderer);
                if (TryGetCandidateBoxDistance(normalizedRay, in box, smallestDistance, out float boxDistance, out bool boxChecked))
                    buffer[count++] = new PickCandidate(pickAdapter, boxDistance, order++, boxChecked);
            }

            if (count > 1)
                buffer.AsSpan(0, count).Sort();

            for (int i = 0; i < count; i++)
            {
                ref readonly PickCandidate candidate = ref buffer[i];
                if (candidate.BoxDistance >= smallestDistance)
                    break;

                float? hit = candidate.BoxChecked
                    ? candidate.Adapter.GetIntersectionPositionAfterBoxCheck(renderer, normalizedRay)
                    : candidate.Adapter.GetIntersectionPosition(renderer, normalizedRay);
                if (hit is float distance &&
                    (distance < smallestDistance || (found && distance == smallestDistance && candidate.Order < bestOrder)))
                {
                    smallestDistance = distance;
                    bestOrder = candidate.Order;
                    assetId = candidate.Adapter.AssetID;
                    host = candidate.Adapter.TargetAsset as AssetHost;
                    legacyAsset = candidate.Adapter.TargetAsset as Asset;
                    found = true;
                }
            }
        }
        finally
        {
            ReleaseScratchBuffer(buffer, count);
        }

        return found;
    }
}
