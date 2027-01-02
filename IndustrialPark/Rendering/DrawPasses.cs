using IndustrialPark.Assets;
using System;

namespace IndustrialPark.Rendering;

/// <summary>
/// The order the games draw model parts in: opaque parts, then blended parts by layer. Within a layer, parts that opt out of
/// sorting come before the ones sorted by distance.
/// </summary>
/// <remarks>A set of passes is stored as a <see cref="ulong"/> with one bit per pass.</remarks>
internal static class DrawPasses
{
    public const int Opaque = 0;
    private const int Last = 63;

    /// <summary>The pass of blended assets that aren't drawn through a pipe info entry.</summary>
    public static readonly int Default = ForLayer((int)PIPTLayerType.NORMAL, sortDisabled: false);

    public static int ForLayer(int layer, bool sortDisabled) => Math.Min(layer * 2 + (sortDisabled ? 1 : 2), Last);
}
