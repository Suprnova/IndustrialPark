using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using EvilCameraAsset = EvilHop.Assets.CameraAsset;
using EvilEntityAsset = EvilHop.Assets.EntityAsset;
using EvilFogAsset = EvilHop.Assets.FogAsset;
using EvilScriptAsset = EvilHop.Assets.ScriptAsset;
using EvilWireframeAsset = EvilHop.Assets.WireframeAsset;

namespace IndustrialPark.AssetEditors;

public static class AssetEditorCapabilityResolver
{
    public static bool CanSetupCam(AssetHost host) =>
        host?.EvilHopAsset is EvilCameraAsset;

    public static bool CanSetupAddSelected(AssetHost host) =>
        EvilHopAddSelectedAdapter.CanSetupAddSelected(host);

    public static bool CanSetupScrp(AssetHost host) =>
        host?.EvilHopAsset is EvilScriptAsset;

    public static bool CanSetupWire(AssetHost host) =>
        host?.EvilHopAsset is EvilWireframeAsset;

    public static bool CanSetupFog(AssetHost host) =>
        host?.EvilHopAsset is EvilFogAsset;

    public static bool CanSetupCopyPasteTransformation(
        AssetHost host,
        AssetTransformationCoordinator transformationCoordinator = null) =>
        (transformationCoordinator ?? AssetTransformationCoordinator.Default).CanSetupCopyPasteTransformation(host);

    public static bool CanSetupBakeScaleRot(AssetHost host)
    {
        if (host == null)
            return false;

        bool isEntity = host.LegacyAsset is EntityAsset || host.EvilHopAsset is EvilEntityAsset;
        if (!isEntity)
            return false;

        return host.AssetType is not (
            AssetType.Trigger or
            AssetType.Pickup or
            AssetType.Player or
            AssetType.UI or
            AssetType.UIFont);
    }
}
