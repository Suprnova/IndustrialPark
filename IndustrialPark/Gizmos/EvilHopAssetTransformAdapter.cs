using EvilHop.Assets;
using IndustrialPark.Archives;

namespace IndustrialPark.Gizmos;

public static class EvilHopAssetTransformAdapter
{
    public static IAssetTransformAdapter Create(AssetHost host)
    {
        if (host == null || !host.IsEvilHopBacked || host.EvilHopAsset == null)
            return null;

        return host.EvilHopAsset switch
        {
            TriggerAsset trigger => new EvilHopTriggerTransformAdapter(host, trigger),
            EvilHop.Assets.EntityAsset entity => new EvilHopEntityTransformAdapter(host, entity),
            CameraAsset camera => new EvilHopCameraTransformAdapter(host, camera),
            VolumeAsset volume => new EvilHopVolumeTransformAdapter(host, volume),
            SoundFXAsset sfx => new EvilHopSoundTransformAdapter(host, sfx),
            MovePointAsset movePoint => new EvilHopMovePointTransformAdapter(host, movePoint),
            MarkerAsset marker => new EvilHopMarkerTransformAdapter(host, marker),
            LightAsset light => new EvilHopLightTransformAdapter(host, light),
            SoundEffectAsset soundEffect => new EvilHopSoundEffectTransformAdapter(host, soundEffect),
            ZipLineAsset zipLine => new EvilHopZipLineTransformAdapter(host, zipLine),
            DuplicatorAsset duplicator => new EvilHopDuplicatorTransformAdapter(host, duplicator),
            EnemySBDynamicAsset enemy => new EvilHopEnemySBTransformAdapter(host, enemy),
            PointerDynamicAsset pointer => new EvilHopPointerTransformAdapter(host, pointer),
            RingDynamicAsset ring => new EvilHopRingTransformAdapter(host, ring),
            TeleportDynamicAsset teleport => new EvilHopTeleportTransformAdapter(host, teleport),
            DashTrackAsset or
            GrassMeshAsset or
            NavigationMeshAsset => new EvilHopNonMovableTransformAdapter(host),
            _ => null
        };
    }
}
