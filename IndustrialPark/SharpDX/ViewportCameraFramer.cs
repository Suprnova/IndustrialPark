using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Gizmos;
using SharpDX;
using System;

namespace IndustrialPark;

public interface IAssetBoundingBoxProvider
{
    bool TryGetBoundingBox(uint assetID, out BoundingBox box);
}

public sealed class ViewportCameraFramer
{
    private readonly IAssetTransformAdapterFactory transformAdapterFactory;
    private readonly IAssetBoundingBoxProvider defaultBoundingBoxProvider;

    public static ViewportCameraFramer Default { get; } = new();

    public ViewportCameraFramer(
        IAssetTransformAdapterFactory transformAdapterFactory = null,
        IAssetBoundingBoxProvider boundingBoxProvider = null)
    {
        this.transformAdapterFactory = transformAdapterFactory ?? DefaultAssetTransformAdapterFactory.Instance;
        defaultBoundingBoxProvider = boundingBoxProvider;
    }

    public void SetPositionCamera(SharpCamera camera, AssetCAM cam)
    {
        ArgumentNullException.ThrowIfNull(camera);
        ArgumentNullException.ThrowIfNull(cam);

        camera.SetCameraBasis(
            new Vector3(cam.PositionX, cam.PositionY, cam.PositionZ),
            new Vector3(cam.NormalizedForwardX, cam.NormalizedForwardY, cam.NormalizedForwardZ),
            new Vector3(cam.NormalizedUpX, cam.NormalizedUpY, cam.NormalizedUpZ));
    }

    public void SetPositionFlyEntry(SharpCamera camera, FlyFrame cam)
    {
        ArgumentNullException.ThrowIfNull(camera);
        ArgumentNullException.ThrowIfNull(cam);

        camera.SetCameraBasis(
            cam.CameraPosition,
            -cam.CameraNormalizedBackward,
            cam.CameraNormalizedUp);
    }

    public void ShowAssetOnViewport(SharpCamera camera, IClickableAsset asset)
    {
        ArgumentNullException.ThrowIfNull(camera);

        if (asset is AssetCAM cam)
            SetPositionCamera(camera, cam);
        else if (asset != null)
            camera.FrameBoundingBox(asset.GetBoundingBox());
    }

    public void ShowAssetOnViewport(
        SharpCamera camera,
        IPositionableAsset asset,
        IAssetBoundingBoxProvider boundingBoxProvider = null)
    {
        ArgumentNullException.ThrowIfNull(camera);

        if (asset == null)
            return;

        if (asset is AssetCAM cam)
        {
            SetPositionCamera(camera, cam);
            return;
        }

        var bboxProvider = boundingBoxProvider ?? defaultBoundingBoxProvider;
        if (bboxProvider != null && bboxProvider.TryGetBoundingBox(asset.assetID, out BoundingBox box))
        {
            camera.FrameBoundingBox(box);
            return;
        }

        if (asset is IClickableAsset clickable)
        {
            camera.FrameBoundingBox(clickable.GetBoundingBox());
            return;
        }

        camera.SetPosition(SharpCamera.SanitizeFinite(new Vector3(asset.PositionX, asset.PositionY, asset.PositionZ)) - 10f * camera.Forward);
    }

    public void ShowAssetOnViewport(
        SharpCamera camera,
        AssetHost host,
        IAssetBoundingBoxProvider boundingBoxProvider = null)
    {
        ArgumentNullException.ThrowIfNull(camera);

        if (host == null)
            return;

        if (host.LegacyAsset is AssetCAM legacyCam)
        {
            SetPositionCamera(camera, legacyCam);
            return;
        }

        if (host.EvilHopAsset is EvilHop.Assets.CameraAsset evilCam)
        {
            camera.SetCameraBasis(
                new Vector3(evilCam.Position.X, evilCam.Position.Y, evilCam.Position.Z),
                new Vector3(evilCam.Forward.X, evilCam.Forward.Y, evilCam.Forward.Z),
                new Vector3(evilCam.Up.X, evilCam.Up.Y, evilCam.Up.Z));
            return;
        }

        var bboxProvider = boundingBoxProvider ?? defaultBoundingBoxProvider;
        if (bboxProvider != null && bboxProvider.TryGetBoundingBox(host.AssetID, out BoundingBox box))
        {
            camera.FrameBoundingBox(box);
            return;
        }

        if (host.LegacyAsset is IClickableAsset clickable)
        {
            camera.FrameBoundingBox(clickable.GetBoundingBox());
            return;
        }

        var adapter = transformAdapterFactory.CreateTransformAdapter(host);
        if (adapter == null)
            return;

        if (adapter.HasBoxBounds || host.EvilHopAsset is EvilHop.Assets.VolumeAsset)
            camera.FrameBoundingBox(adapter.GetFallbackBoundingBox());
        else if (adapter.IsPositionable)
            camera.SetPosition(SharpCamera.SanitizeFinite(adapter.Position) - 10f * camera.Forward);
    }
}
