using EvilHop.Assets;
using IndustrialPark.Archives;
using SharpDX;
using System;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialPark.Gizmos;

internal sealed class EvilHopSoundTransformAdapter : EvilHopTransformAdapterBase
{
    private readonly SoundFXAsset sfx;
    private bool hasCachedAttachmentResolution;
    private uint cachedAttachId;
    private bool cachedHasResolvedAttachment;
    private NumVector3 cachedAttachPosition;

    public EvilHopSoundTransformAdapter(AssetHost host, SoundFXAsset sfx)
        : base(host)
    {
        this.sfx = sfx ?? throw new ArgumentNullException(nameof(sfx));
    }

    public override bool CanMove =>
        sfx.Positional && (!sfx.PlayFromEntity || !TryGetCachedAttachPosition(out _));

    public override bool CanScale => sfx.Positional;

    public override TransformMovabilityCacheKey GetMovabilityCacheKey() =>
        new(
            CanMove: false,
            UsesAttachmentKey: true,
            Positional: sfx.Positional,
            PlayFromEntity: sfx.PlayFromEntity,
            AttachId: sfx.AttachId.Value);

    public override void RefreshAttachmentState()
    {
        hasCachedAttachmentResolution = false;
        cachedAttachId = 0;
        cachedHasResolvedAttachment = false;
        cachedAttachPosition = default;
    }

    public override Vector3 Position
    {
        get => ToSharp(sfx.Position);
        set => sfx.Position = ToNumerics(value);
    }

    public override Vector3 GetScaleGizmoPosition()
    {
        if (sfx.PlayFromEntity && TryGetCachedAttachPosition(out NumVector3 attachedPos))
            return ToSharp(attachedPos);

        return Position;
    }

    public override Vector3 Scale
    {
        get => new(sfx.InnerRadius);
        set
        {
            float nextInner = MathF.Max(0f, ResolveUniformScaleDelta(sfx.InnerRadius, value));
            float appliedDelta = nextInner - sfx.InnerRadius;
            sfx.OuterRadius = MathF.Max(0f, sfx.OuterRadius + appliedDelta);
            sfx.InnerRadius = nextInner;
        }
    }

    private bool TryGetCachedAttachPosition(out NumVector3 attachedPosition)
    {
        uint attachId = sfx.AttachId.Value;
        if (!hasCachedAttachmentResolution || cachedAttachId != attachId)
        {
            cachedAttachId = attachId;
            cachedHasResolvedAttachment = EvilHopHostLookups.TryGetAttachPosition(Host, attachId, out cachedAttachPosition);
            hasCachedAttachmentResolution = true;
        }

        attachedPosition = cachedAttachPosition;
        return cachedHasResolvedAttachment;
    }
}
