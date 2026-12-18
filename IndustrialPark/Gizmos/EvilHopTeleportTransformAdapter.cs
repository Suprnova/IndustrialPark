using EvilHop.Assets;
using IndustrialPark.Archives;
using SharpDX;
using System;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialPark.Gizmos;

internal sealed class EvilHopTeleportTransformAdapter : EvilHopTransformAdapterBase
{
    private readonly TeleportDynamicAsset teleport;
    private bool hasCachedMarkerResolution;
    private uint cachedMarkerId;
    private AssetHost cachedMarkerHost;

    public EvilHopTeleportTransformAdapter(AssetHost host, TeleportDynamicAsset teleport)
        : base(host)
    {
        this.teleport = teleport ?? throw new ArgumentNullException(nameof(teleport));
    }

    public override bool CanMove =>
        teleport.MarkerId.Value != 0 && TryGetCachedMarkerHost(out _);

    public override uint LinkedMarkerAssetId => teleport.MarkerId.Value;

    public override bool TryGetLinkedMarkerHost(out AssetHost markerHost) =>
        TryGetCachedMarkerHost(out markerHost);

    public override TransformMovabilityCacheKey GetMovabilityCacheKey() =>
        new(
            CanMove: false,
            UsesAttachmentKey: false,
            Positional: false,
            PlayFromEntity: false,
            AttachId: 0,
            LinkedMarkerId: teleport.MarkerId.Value);

    public override void RefreshAttachmentState()
    {
        hasCachedMarkerResolution = false;
        cachedMarkerId = 0;
        cachedMarkerHost = null;
    }

    public override Vector3 Position
    {
        get => TryGetCachedMarkerHost(out AssetHost markerHost) &&
               EvilHopHostLookups.TryExtractMarkerPosition(markerHost, out NumVector3 markerPos)
            ? ToSharp(markerPos)
            : Vector3.Zero;
        set
        {
            var num = ToNumerics(value);
            if (TryGetCachedMarkerHost(out AssetHost markerHost) &&
                EvilHopHostLookups.TryWriteMarkerPosition(markerHost, num))
            {
                return;
            }

            EvilHopHostLookups.TrySetMarkerPosition(Host, teleport.MarkerId.Value, num);
        }
    }

    private bool TryGetCachedMarkerHost(out AssetHost markerHost)
    {
        uint markerId = teleport.MarkerId.Value;
        if (markerId == 0)
        {
            hasCachedMarkerResolution = true;
            cachedMarkerId = 0;
            cachedMarkerHost = null;
            markerHost = null;
            return false;
        }

        if (!hasCachedMarkerResolution || cachedMarkerId != markerId)
        {
            cachedMarkerId = markerId;
            cachedMarkerHost = EvilHopHostLookups.TryGetMarkerHost(Host, markerId, out AssetHost resolved)
                ? resolved
                : null;
            hasCachedMarkerResolution = true;
        }

        markerHost = cachedMarkerHost;
        return markerHost != null;
    }
}
