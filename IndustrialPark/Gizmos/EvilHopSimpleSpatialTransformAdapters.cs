using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using IndustrialPark.Rendering;

namespace IndustrialPark.Gizmos;

internal sealed class EvilHopMovePointTransformAdapter : EvilHopTransformAdapterBase
{
    private const float MinMovePointArenaRadius = 0.001f;

    private readonly MovePointAsset movePoint;
    private readonly SceneStateService sceneState;

    public EvilHopMovePointTransformAdapter(AssetHost host, MovePointAsset movePoint, SceneStateService sceneState = null)
        : base(host)
    {
        this.movePoint = movePoint ?? throw new ArgumentNullException(nameof(movePoint));
        this.sceneState = sceneState;
    }

    private bool DrawAsPoint => (sceneState ?? SceneStateService.Default).DrawMovePointsAsPoints;

    public override bool CanScale => movePoint.ArenaRadius > 0f && !DrawAsPoint;

    public override Vector3 Position
    {
        get => ToSharp(movePoint.Position);
        set => movePoint.Position = ToNumerics(value);
    }

    public override Vector3 Scale
    {
        get => new(movePoint.ArenaRadius > 0f && !DrawAsPoint ? movePoint.ArenaRadius : 1f);
        set
        {
            if (movePoint.ArenaRadius > 0f && !DrawAsPoint)
                movePoint.ArenaRadius = MathF.Max(MinMovePointArenaRadius, ResolveUniformScaleDelta(movePoint.ArenaRadius, value));
        }
    }
}

internal sealed class EvilHopMarkerTransformAdapter : EvilHopTransformAdapterBase
{
    private readonly MarkerAsset marker;

    public EvilHopMarkerTransformAdapter(AssetHost host, MarkerAsset marker)
        : base(host)
    {
        this.marker = marker ?? throw new ArgumentNullException(nameof(marker));
    }

    public override bool IsMarker => true;

    public override Vector3 Position
    {
        get => ToSharp(marker.Position);
        set => marker.Position = ToNumerics(value);
    }
}

internal sealed class EvilHopLightTransformAdapter : EvilHopTransformAdapterBase
{
    private readonly LightAsset light;

    public EvilHopLightTransformAdapter(AssetHost host, LightAsset light)
        : base(host)
    {
        this.light = light ?? throw new ArgumentNullException(nameof(light));
    }

    public override Vector3 Position
    {
        get => ToSharp(light.Position);
        set => light.Position = ToNumerics(value);
    }
}

internal sealed class EvilHopSoundEffectTransformAdapter : EvilHopTransformAdapterBase
{
    private readonly SoundEffectAsset soundEffect;

    public EvilHopSoundEffectTransformAdapter(AssetHost host, SoundEffectAsset soundEffect)
        : base(host)
    {
        this.soundEffect = soundEffect ?? throw new ArgumentNullException(nameof(soundEffect));
    }

    public override Vector3 Position
    {
        get => ToSharp(soundEffect.Position);
        set => soundEffect.Position = ToNumerics(value);
    }
}

internal sealed class EvilHopZipLineTransformAdapter : EvilHopTransformAdapterBase
{
    private readonly ZipLineAsset zipLine;

    public EvilHopZipLineTransformAdapter(AssetHost host, ZipLineAsset zipLine)
        : base(host)
    {
        this.zipLine = zipLine ?? throw new ArgumentNullException(nameof(zipLine));
    }

    public override Vector3 Position
    {
        get => ToSharp(zipLine.Position);
        set => zipLine.Position = ToNumerics(value);
    }
}

internal sealed class EvilHopNonMovableTransformAdapter : EvilHopTransformAdapterBase
{
    public EvilHopNonMovableTransformAdapter(AssetHost host)
        : base(host)
    {
    }

    public override bool CanMove => false;
}
