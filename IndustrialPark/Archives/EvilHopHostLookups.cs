using EvilHop.Assets;
using IndustrialPark.Assets;
using System;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace IndustrialPark.Archives;

public static class EvilHopHostLookups
{
    private sealed class HostLookupState
    {
        public Func<uint, Vector3?> AttachPositionLookup;
        public Func<uint, (float InnerRadius, float OuterRadius)?> SoundGroupRadiiLookup;
        public Func<uint, Vector3?> MarkerPositionLookup;
        public Func<uint, Vector3, bool> MarkerPositionWriter;
        public Func<uint, AssetHost> MarkerHostLookup;
    }

    private static readonly ConditionalWeakTable<AssetHost, HostLookupState> States = new();

    public static void SetAttachPositionLookup(AssetHost host, Func<uint, Vector3?> lookup)
    {
        if (host == null)
            return;

        States.GetOrCreateValue(host).AttachPositionLookup = lookup;
    }

    public static bool TryGetAttachPosition(AssetHost host, uint attachId, out Vector3 position)
    {
        position = default;
        if (host == null || attachId == 0)
            return false;

        if (!States.TryGetValue(host, out HostLookupState state) || state.AttachPositionLookup == null)
            return false;

        Vector3? resolved = state.AttachPositionLookup(attachId);
        if (!resolved.HasValue)
            return false;

        position = resolved.Value;
        return true;
    }

    public static void SetSoundGroupRadiiLookup(AssetHost host, Func<uint, (float InnerRadius, float OuterRadius)?> lookup)
    {
        if (host == null)
            return;

        States.GetOrCreateValue(host).SoundGroupRadiiLookup = lookup;
    }

    public static bool TryGetSoundGroupRadii(AssetHost host, uint soundGroupId, out float innerRadius, out float outerRadius)
    {
        innerRadius = 0f;
        outerRadius = 0f;
        if (host == null || soundGroupId == 0)
            return false;

        if (!States.TryGetValue(host, out HostLookupState state) || state.SoundGroupRadiiLookup == null)
            return false;

        (float InnerRadius, float OuterRadius)? resolved = state.SoundGroupRadiiLookup(soundGroupId);
        if (!resolved.HasValue)
            return false;

        innerRadius = resolved.Value.InnerRadius;
        outerRadius = resolved.Value.OuterRadius;
        return true;
    }

    public static void SetMarkerPositionLookup(AssetHost host, Func<uint, Vector3?> lookup)
    {
        if (host == null)
            return;

        States.GetOrCreateValue(host).MarkerPositionLookup = lookup;
    }

    public static bool TryGetMarkerPosition(AssetHost host, uint markerId, out Vector3 position)
    {
        position = default;
        if (host == null || markerId == 0)
            return false;

        if (!States.TryGetValue(host, out HostLookupState state) || state.MarkerPositionLookup == null)
            return false;

        Vector3? resolved = state.MarkerPositionLookup(markerId);
        if (!resolved.HasValue)
            return false;

        position = resolved.Value;
        return true;
    }

    public static void SetMarkerPositionWriter(AssetHost host, Func<uint, Vector3, bool> writer)
    {
        if (host == null)
            return;

        States.GetOrCreateValue(host).MarkerPositionWriter = writer;
    }

    public static bool TrySetMarkerPosition(AssetHost host, uint markerId, Vector3 position)
    {
        if (host == null || markerId == 0)
            return false;

        if (!States.TryGetValue(host, out HostLookupState state) || state.MarkerPositionWriter == null)
            return false;

        return state.MarkerPositionWriter(markerId, position);
    }

    public static void SetMarkerHostLookup(AssetHost host, Func<uint, AssetHost> lookup)
    {
        if (host == null)
            return;

        States.GetOrCreateValue(host).MarkerHostLookup = lookup;
    }

    public static bool TryGetMarkerHost(AssetHost host, uint markerId, out AssetHost markerHost)
    {
        markerHost = null;
        if (host == null || markerId == 0)
            return false;

        if (!States.TryGetValue(host, out HostLookupState state) || state.MarkerHostLookup == null)
            return false;

        AssetHost resolved = state.MarkerHostLookup(markerId);
        if (resolved == null)
            return false;

        markerHost = resolved;
        return true;
    }

    public static void Clear(AssetHost host)
    {
        if (host != null)
            States.Remove(host);
    }

    public static bool TryExtractWorldPosition(AssetHost host, out Vector3 position)
    {
        position = default;
        if (host == null)
            return false;

        if (host.IsEvilHopBacked)
        {
            switch (host.EvilHopAsset)
            {
                case EvilHop.Assets.EntityAsset entity:
                    position = entity.Position;
                    return true;
                case MarkerAsset marker:
                    position = marker.Position;
                    return true;
                case MovePointAsset movePoint:
                    position = movePoint.Position;
                    return true;
                case CameraAsset camera:
                    position = camera.Position;
                    return true;
                case LightAsset light:
                    position = light.Position;
                    return true;
                case SoundFXAsset sfx:
                    position = sfx.Position;
                    return true;
                case SoundEffectAsset sdfx:
                    position = sdfx.Position;
                    return true;
                case DuplicatorAsset duplicator:
                    if (duplicator.Template == null)
                        return false;
                    position = duplicator.Template.Position;
                    return true;
                case VolumeAsset { Shape: VolumeAsset.Bound.Box box }:
                    position = (box.Lower + box.Upper) * 0.5f;
                    return true;
                case VolumeAsset { Shape: VolumeAsset.Bound.Sphere sphere }:
                    position = sphere.Center;
                    return true;
                case VolumeAsset { Shape: VolumeAsset.Bound.Cylinder cylinder }:
                    position = cylinder.Center;
                    return true;
                case ZipLineAsset zipLine:
                    position = zipLine.Position;
                    return true;
                case EnemySBDynamicAsset enemy:
                    position = enemy.Position;
                    return true;
                case EnemyIN2DynamicAsset enemy:
                    position = enemy.Position;
                    return true;
                case EnemyRATSDynamicAsset enemy:
                    position = enemy.Position;
                    return true;
                case PointerDynamicAsset pointer:
                    position = pointer.Position;
                    return true;
                case RingDynamicAsset ring:
                    position = ring.Physical.Location;
                    return true;
                case TeleportDynamicAsset teleport:
                    return TryGetMarkerPosition(host, teleport.MarkerId.Value, out position);
                case CameraPresetDynamicAsset camPreset:
                    position = camPreset.Physical.Location;
                    return true;
                case ContextObjectSpringboardDynamicAsset springboard:
                    position = springboard.Physical.Position;
                    return true;
                case FreezableObjectDynamicAsset freezable:
                    position = freezable.Physical.Position;
                    return true;
                case INPickupDynamicAsset inPickup:
                    position = inPickup.Physical.Position;
                    return true;
                case InteractionSwitchLeverDynamicAsset lever:
                    position = lever.Physical.Position;
                    return true;
                case InterestPointerDynamicAsset interestPointer:
                    position = interestPointer.Physical.Position;
                    return true;
                case VentDynamicAsset vent:
                    position = vent.Physical.Location;
                    return true;
                case EffectFlamethrowerDynamicAsset flamethrower:
                    position = flamethrower.Physical.Position;
                    return true;
                case EffectLightDynamicAsset effectLight:
                    position = effectLight.Physical.Center;
                    return true;
                case EffectLightningDynamicAsset lightning:
                    position = lightning.Physical.StartPosition;
                    return true;
                case EffectParticleGeneratorDynamicAsset particleGenerator:
                    position = particleGenerator.Physical.Location;
                    return true;
                case EffectRumbleSphericalEmitterDynamicAsset rumble:
                    position = rumble.Physical.Position;
                    return true;
                case EffectScreenWarpDynamicAsset screenWarp:
                    position = screenWarp.Physical.Position;
                    return true;
                case EffectSmokeEmitterDynamicAsset smokeEmitter:
                    position = smokeEmitter.Physical.Location;
                    return true;
                case TrainCarDynamicAsset trainCar:
                    position = trainCar.Position;
                    return true;
                case CarryingCarryableObjectDynamicAsset carryable:
                    position = carryable.Position;
                    return true;
                case EffectSparkEmitterDynamicAsset sparkEmitter:
                    position = sparkEmitter.Physical.Position;
                    return true;
                case FlameEmitterDynamicAsset flameEmitter:
                    position = flameEmitter.Physical.Location;
                    return true;
                case HUDCompassObjectDynamicAsset compassObject:
                    position = compassObject.Physical.Location;
                    return true;
                case IncrediblesIconDynamicAsset incrediblesIcon:
                    position = incrediblesIcon.Physical.Position;
                    return true;
                case NPCCoverPointDynamicAsset coverPoint:
                    position = coverPoint.Physical.Location;
                    return true;
                default:
                    return false;
            }
        }

        if (host.LegacyAsset is IClickableAsset clickable)
        {
            position = new Vector3(clickable.PositionX, clickable.PositionY, clickable.PositionZ);
            return true;
        }

        return false;
    }

    public static bool TryExtractSoundGroupRadii(AssetHost host, out float innerRadius, out float outerRadius)
    {
        innerRadius = 0f;
        outerRadius = 0f;
        if (host == null)
            return false;

        if (host.IsEvilHopBacked && host.EvilHopAsset is SoundGroupAsset sgrp)
        {
            innerRadius = sgrp.InnerRadius;
            outerRadius = sgrp.OuterRadius;
            return true;
        }

        if (host.LegacyAsset is AssetSGRP legacySgrp)
        {
            innerRadius = legacySgrp.InnerRadius;
            outerRadius = legacySgrp.OuterRadius;
            return true;
        }

        return false;
    }

    public static bool TryExtractMarkerPosition(AssetHost host, out Vector3 position)
    {
        position = default;
        if (host == null)
            return false;

        if (host.IsEvilHopBacked && host.EvilHopAsset is MarkerAsset marker)
        {
            position = marker.Position;
            return true;
        }

        if (host.LegacyAsset is AssetMRKR legacyMarker)
        {
            position = new Vector3(legacyMarker.PositionX, legacyMarker.PositionY, legacyMarker.PositionZ);
            return true;
        }

        return false;
    }

    public static bool TryWriteMarkerPosition(AssetHost host, Vector3 position)
    {
        if (host == null)
            return false;

        if (host.IsEvilHopBacked && host.EvilHopAsset is MarkerAsset marker)
        {
            marker.Position = position;
            host.IsInvisible = true;
            AssetServices.RenderInvalidator?.RecalculateTransformation(host.AssetID);
            return true;
        }

        if (host.LegacyAsset is AssetMRKR legacyMarker)
        {
            legacyMarker.PositionX = position.X;
            legacyMarker.PositionY = position.Y;
            legacyMarker.PositionZ = position.Z;
            host.IsInvisible = true;
            AssetServices.RenderInvalidator?.RecalculateTransformation(legacyMarker);
            return true;
        }

        return false;
    }

    public static IndustrialPark.Assets.Asset ResolveLegacyAttachAsset(AssetHost target)
    {
        if (target == null)
            return null;

        if (target.LegacyAsset != null)
            return target.LegacyAsset;

        if (target.IsEvilHopBacked && TryExtractWorldPosition(target, out Vector3 position))
        {
            return new AssetMRKR(target.AssetName ?? string.Empty, new SharpDX.Vector3(position.X, position.Y, position.Z))
            {
                assetID = target.AssetID
            };
        }

        return null;
    }

    public static AssetSGRP ResolveLegacySoundGroup(AssetHost target)
    {
        if (target == null)
            return null;

        if (target.LegacyAsset is AssetSGRP legacySgrp)
            return legacySgrp;

        if (target.IsEvilHopBacked && TryExtractSoundGroupRadii(target, out float innerRadius, out float outerRadius))
        {
            return new AssetSGRP(target.AssetName ?? string.Empty)
            {
                assetID = target.AssetID,
                InnerRadius = innerRadius,
                OuterRadius = outerRadius
            };
        }

        return null;
    }

    public static AssetMRKR ResolveLegacyMarker(AssetHost target)
    {
        if (target == null)
            return null;

        if (target.LegacyAsset is AssetMRKR legacyMarker)
            return legacyMarker;

        if (target.IsEvilHopBacked && TryExtractMarkerPosition(target, out Vector3 position))
            return new EvilHopMarkerProxy(target, position);

        return null;
    }

    private sealed class EvilHopMarkerProxy : AssetMRKR
    {
        private readonly AssetHost host;

        public EvilHopMarkerProxy(AssetHost host, Vector3 initialPosition)
            : base(host.AssetName ?? string.Empty, new SharpDX.Vector3(initialPosition.X, initialPosition.Y, initialPosition.Z))
        {
            this.host = host;
            assetID = host.AssetID;
        }

        public override AssetSingle PositionX
        {
            get => TryExtractMarkerPosition(host, out Vector3 pos) ? pos.X : base.PositionX;
            set
            {
                base.PositionX = value;
                Vector3 current = TryExtractMarkerPosition(host, out Vector3 pos) ? pos : default;
                if (TryWriteMarkerPosition(host, new Vector3(value, current.Y, current.Z)))
                    host.NotifyAssetChanged(hard: false);
            }
        }

        public override AssetSingle PositionY
        {
            get => TryExtractMarkerPosition(host, out Vector3 pos) ? pos.Y : base.PositionY;
            set
            {
                base.PositionY = value;
                Vector3 current = TryExtractMarkerPosition(host, out Vector3 pos) ? pos : default;
                if (TryWriteMarkerPosition(host, new Vector3(current.X, value, current.Z)))
                    host.NotifyAssetChanged(hard: false);
            }
        }

        public override AssetSingle PositionZ
        {
            get => TryExtractMarkerPosition(host, out Vector3 pos) ? pos.Z : base.PositionZ;
            set
            {
                base.PositionZ = value;
                Vector3 current = TryExtractMarkerPosition(host, out Vector3 pos) ? pos : default;
                if (TryWriteMarkerPosition(host, new Vector3(current.X, current.Y, value)))
                    host.NotifyAssetChanged(hard: false);
            }
        }
    }
}
