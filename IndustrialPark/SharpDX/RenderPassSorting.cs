using IndustrialPark.Assets;
using SharpDX;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark;

internal readonly record struct UiRenderEntry(IAssetRenderAdapter Adapter, float PositionZ, int Sequence);

internal static class RenderPassSorting
{
    public static readonly IComparer<SharpRenderer.JspRenderNode> JspNodeComparer = Comparer<SharpRenderer.JspRenderNode>.Create(static (a, b) =>
    {
        ref readonly var nodeA = ref a.NodeInfos[a.AtomicIndex];
        ref readonly var nodeB = ref b.NodeInfos[b.AtomicIndex];
        int sortOrderComparison = nodeA.sortOrder.CompareTo(nodeB.sortOrder);
        if (sortOrderComparison != 0)
            return sortOrderComparison;
        int depthWriteComparison = nodeA.DisableZBufferWrite.CompareTo(nodeB.DisableZBufferWrite);
        if (depthWriteComparison != 0)
            return depthWriteComparison;
        return a.Sequence.CompareTo(b.Sequence);
    });

    public static readonly IComparer<SharpRenderer.TransparentRenderEntry> TransparentDepthComparer = Comparer<SharpRenderer.TransparentRenderEntry>.Create(static (a, b) =>
    {
        int depthComparison = b.Depth.CompareTo(a.Depth);
        if (depthComparison != 0)
            return depthComparison;
        return a.Asset.assetID.CompareTo(b.Asset.assetID);
    });

    public static readonly IComparer<SharpRenderer.TransparentAdapterEntry> TransparentAdapterDepthComparer = Comparer<SharpRenderer.TransparentAdapterEntry>.Create(static (a, b) =>
    {
        int passComparison = (a.Pass ?? DrawPasses.Default).CompareTo(b.Pass ?? DrawPasses.Default);
        if (passComparison != 0)
            return passComparison;
        int depthComparison = b.Depth.CompareTo(a.Depth);
        if (depthComparison != 0)
            return depthComparison;
        return a.Adapter.AssetID.CompareTo(b.Adapter.AssetID);
    });

    public static readonly IComparer<UiRenderEntry> UiAssetComparer = Comparer<UiRenderEntry>.Create(static (a, b) =>
    {
        int zComparison = b.PositionZ.CompareTo(a.PositionZ);
        if (zComparison != 0)
            return zComparison;
        return a.Sequence.CompareTo(b.Sequence);
    });

    public static void SortJspNodes(List<SharpRenderer.JspRenderNode> nodes) =>
        nodes.Sort(JspNodeComparer);

    public static void SortTransparentEntries(List<SharpRenderer.TransparentRenderEntry> entries) =>
        entries.Sort(TransparentDepthComparer);

    public static void SortTransparentAdapterEntries(List<SharpRenderer.TransparentAdapterEntry> entries) =>
        entries.Sort(TransparentAdapterDepthComparer);

    /// <summary>
    /// The distance to the center of a widget. Unlike its camera depth, this stays the same while the camera turns, so
    /// overlapping widgets keep their order.
    /// </summary>
    public static float GetWidgetDistance(IAssetRenderAdapter widget, Vector3 cameraPosition)
    {
        BoundingBox box = (widget as IAssetPickAdapter)?.GetBoundingBox() ?? default;
        return box.Minimum != box.Maximum
            ? Vector3.Distance(cameraPosition, box.Center)
            : widget.GetDistanceFrom(cameraPosition);
    }

    /// <summary>Inserts a sky dome after those with the same or a lower order, as the games do.</summary>
    public static void InsertSkyDome(List<IAssetRenderAdapter> skyDomes, IAssetRenderAdapter skyDome)
    {
        int index = skyDomes.Count;
        while (index > 0 && skyDomes[index - 1].SkyDomeOrder > skyDome.SkyDomeOrder)
            index--;
        skyDomes.Insert(index, skyDome);
    }

    public static void SortUiEntries(List<UiRenderEntry> entries) =>
        entries.Sort(UiAssetComparer);

    public static bool ShouldDrawAtomic(
        ref BoundingFrustum frustum,
        IReadOnlyList<RenderWareModelFile.AtomicBounds> atomicBounds,
        int atomicIndex,
        bool isSelected)
    {
        if (isSelected)
            return true;
        if (atomicBounds == null || atomicIndex < 0 || atomicIndex >= atomicBounds.Count)
            return true;

        var bounds = atomicBounds[atomicIndex];
        if (!bounds.HasGeometry)
            return false;

        BoundingBox box = bounds.BoundingBox;
        return frustum.Intersects(ref box);
    }

    public static IOrderedEnumerable<(AssetJSP Asset, int AtomicIndex, xJSPNodeInfo[] NodeInfos)> OrderJspNodes(
        IEnumerable<(AssetJSP Asset, int AtomicIndex, xJSPNodeInfo[] NodeInfos)> nodes) =>
        nodes.OrderBy(n => n.NodeInfos[n.AtomicIndex].sortOrder)
            .ThenBy(n => n.NodeInfos[n.AtomicIndex].DisableZBufferWrite);
}
