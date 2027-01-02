using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Gizmos;
using Newtonsoft.Json;
using SharpDX;
using System;
using EvilCameraAsset = EvilHop.Assets.CameraAsset;
using EvilDashTrackAsset = EvilHop.Assets.DashTrackAsset;
using EvilGrassMeshAsset = EvilHop.Assets.GrassMeshAsset;
using EvilLightAsset = EvilHop.Assets.LightAsset;
using EvilMovePointAsset = EvilHop.Assets.MovePointAsset;
using EvilNavigationMeshAsset = EvilHop.Assets.NavigationMeshAsset;
using EvilSoundFXAsset = EvilHop.Assets.SoundFXAsset;
using EvilTeleportDynamicAsset = EvilHop.Assets.TeleportDynamicAsset;
using EvilTriggerAsset = EvilHop.Assets.TriggerAsset;
using EvilVolumeAsset = EvilHop.Assets.VolumeAsset;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialPark.AssetEditors;

public sealed class AssetTransformationCoordinator
{
    public static AssetTransformationCoordinator Default { get; } = new(
        DefaultAssetTransformAdapterFactory.Instance,
        AssetServices.NotifyWarning);

    private readonly IAssetTransformAdapterFactory transformAdapterFactory;
    private readonly Action<string> notifyWarning;

    public AssetTransformationCoordinator(IAssetTransformAdapterFactory transformAdapterFactory, Action<string> notifyWarning)
    {
        ArgumentNullException.ThrowIfNull(transformAdapterFactory);
        ArgumentNullException.ThrowIfNull(notifyWarning);
        this.transformAdapterFactory = transformAdapterFactory;
        this.notifyWarning = notifyWarning;
    }

    public bool CanSetupCopyPasteTransformation(AssetHost host)
    {
        if (host == null)
            return false;
        if (host.LegacyAsset != null)
            return host.LegacyAsset is IAssetCopyPasteTransformation;
        if (host.EvilHopAsset is EvilCameraAsset or EvilVolumeAsset or EvilDashTrackAsset or EvilGrassMeshAsset or EvilNavigationMeshAsset)
            return false;
        return transformAdapterFactory.CreateTransformAdapter(host) != null;
    }

    public AssetTransformation GetHostTransformation(AssetHost host)
    {
        if (host == null)
            return null;
        if (host.LegacyAsset is IAssetCopyPasteTransformation legacy)
            return legacy.GetTransformation();

        if (host.EvilHopAsset is EvilTriggerAsset trig)
        {
            if (trig.Kind == EvilTriggerAsset.Shape.Box)
            {
                notifyWarning("Cannot copy transformation for box triggers");
                return null;
            }

            var trigTransform = CreatePositionTransformation(trig.TriggerPosition0.X, trig.TriggerPosition0.Y, trig.TriggerPosition0.Z);
            SetUniformScale(trigTransform, trig.TriggerPosition1.X);
            if (trig.Kind == EvilTriggerAsset.Shape.Cylinder)
                trigTransform._scaleSfxMax = trig.TriggerPosition1.Y;
            return trigTransform;
        }

        var adapter = transformAdapterFactory.CreateTransformAdapter(host);
        if (adapter == null)
            return null;

        var pos = adapter.Position;
        var transformation = CreatePositionTransformation(pos.X, pos.Y, pos.Z);
        if (adapter.CanRotate)
        {
            var eulerDeg = adapter.RotationEulerDegrees;
            transformation._yaw = MathUtil.DegreesToRadians(eulerDeg.X);
            transformation._pitch = MathUtil.DegreesToRadians(eulerDeg.Y);
            transformation._roll = MathUtil.DegreesToRadians(eulerDeg.Z);
        }

        if (host.EvilHopAsset is EvilSoundFXAsset sfx)
        {
            transformation._scaleSingle = sfx.InnerRadius;
            transformation._scaleSfxMin = sfx.InnerRadius;
            transformation._scaleSfxMax = sfx.OuterRadius;
        }
        else if (host.EvilHopAsset is EvilMovePointAsset mvpt)
        {
            transformation._scaleSingle = mvpt.ArenaRadius;
        }
        else if (host.EvilHopAsset is EvilLightAsset lite)
        {
            SetUniformScale(transformation, lite.Radius);
        }
        else if (adapter.CanScale)
        {
            var scale = adapter.Scale;
            transformation._scaleX = scale.X;
            transformation._scaleY = scale.Y;
            transformation._scaleZ = scale.Z;
        }

        return transformation;
    }

    public bool SetHostTransformation(AssetHost host, AssetTransformation transformation)
    {
        if (host == null || transformation == null)
            return false;

        if (host.LegacyAsset is IAssetCopyPasteTransformation legacy)
        {
            legacy.SetTransformation(transformation);
            ((Asset)legacy).InvokePropertyChanged(true);
            return true;
        }

        if (host.EvilHopAsset is EvilTriggerAsset trig)
        {
            if (trig.Kind == EvilTriggerAsset.Shape.Box)
            {
                notifyWarning("Cannot paste transformation for box triggers");
                return false;
            }

            var trigPos = new NumVector3(transformation._positionX, transformation._positionY, transformation._positionZ);
            trig.Position = trigPos;
            trig.TriggerPosition0 = trigPos;
            float maxY = trig.Kind == EvilTriggerAsset.Shape.Cylinder ? transformation._scaleSfxMax : trig.TriggerPosition1.Y;
            trig.TriggerPosition1 = new NumVector3(transformation._scaleSingle, maxY, trig.TriggerPosition1.Z);
            host.NotifyAssetChanged(true);
            return true;
        }

        var adapter = transformAdapterFactory.CreateTransformAdapter(host);
        if (adapter == null)
            return false;

        adapter.Position = new Vector3(transformation._positionX, transformation._positionY, transformation._positionZ);
        if (adapter.CanRotate)
        {
            adapter.RotationEulerDegrees = new Vector3(
                MathUtil.RadiansToDegrees(transformation._yaw),
                MathUtil.RadiansToDegrees(transformation._pitch),
                MathUtil.RadiansToDegrees(transformation._roll));
        }

        if (host.EvilHopAsset is EvilSoundFXAsset sfx)
        {
            sfx.InnerRadius = transformation._scaleSfxMin;
            sfx.OuterRadius = transformation._scaleSfxMax;
        }
        else if (host.EvilHopAsset is EvilMovePointAsset mvpt)
        {
            mvpt.ArenaRadius = transformation._scaleSingle;
        }
        else if (host.EvilHopAsset is EvilLightAsset lite)
        {
            lite.Radius = transformation._scaleSingle;
        }
        else if (adapter.CanScale && host.AssetType != AssetType.Player && host.AssetType != AssetType.Pickup)
        {
            adapter.Scale = new Vector3(transformation._scaleX, transformation._scaleY, transformation._scaleZ);
        }

        host.NotifyAssetChanged(true);
        if (host.IsEvilHopBacked &&
            host.EvilHopAsset is EvilTeleportDynamicAsset teleport &&
            EvilHopHostLookups.TryGetMarkerHost(host, teleport.MarkerId.Value, out AssetHost markerHost))
        {
            markerHost.NotifyAssetChanged(true);
        }
        return true;
    }

    public bool TryCopyHostTransformation(AssetHost host, Action<string> setClipboardText, out Exception error)
    {
        ArgumentNullException.ThrowIfNull(setClipboardText);
        error = null;
        if (host == null)
            return false;

        try
        {
            if (GetHostTransformation(host) is not AssetTransformation transformation)
                return false;

            setClipboardText(JsonConvert.SerializeObject(transformation));
            return true;
        }
        catch (Exception ex)
        {
            error = ex;
            return false;
        }
    }

    public bool TryPasteHostTransformation(AssetHost host, Func<string> getClipboardText, out Exception error)
    {
        ArgumentNullException.ThrowIfNull(getClipboardText);
        error = null;
        if (host == null)
            return false;

        try
        {
            string text = getClipboardText();
            if (string.IsNullOrWhiteSpace(text))
                throw new InvalidOperationException("no transformation found");

            AssetTransformation transformation = JsonConvert.DeserializeObject<AssetTransformation>(text)
                ?? throw new InvalidOperationException("no transformation found");
            return SetHostTransformation(host, transformation);
        }
        catch (Exception ex)
        {
            error = ex;
            return false;
        }
    }

    public static string FormatPasteTransformationError(string errorMessage) =>
        $"There was an error pasting the transformation from clipboard: {errorMessage}. Are you sure you have a transformation copied?";

    private static AssetTransformation CreatePositionTransformation(float x, float y, float z) =>
        new() { _positionX = x, _positionY = y, _positionZ = z };

    private static void SetUniformScale(AssetTransformation transformation, float value)
    {
        transformation._scaleX = value;
        transformation._scaleY = value;
        transformation._scaleZ = value;
        transformation._scaleSingle = value;
        transformation._scaleSfxMin = value;
        transformation._scaleSfxMax = value;
    }
}
