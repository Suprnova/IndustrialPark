using EvilHop.Assets;

namespace IndustrialPark.Archives;

public sealed class EvilHopDynamicScaleHandler : IEvilHopScaleHandler
{
    public bool CanScale(Archive archive, AssetHost host) =>
        host.EvilHopAsset is DuplicatorAsset or LightAsset or ZipLineAsset or RingDynamicAsset
            or EnemySBDynamicAsset or EnemyIN2DynamicAsset or EnemyRATSDynamicAsset
            or CameraAsset or MarkerAsset or PointerDynamicAsset
            or CameraPresetDynamicAsset or ContextObjectSpringboardDynamicAsset
            or FreezableObjectDynamicAsset or INPickupDynamicAsset
            or InteractionSwitchLeverDynamicAsset or InterestPointerDynamicAsset
            or VentDynamicAsset
            or TrainCarDynamicAsset or CarryingCarryableObjectDynamicAsset
            or HUDCompassObjectDynamicAsset or IncrediblesIconDynamicAsset
            or NPCCoverPointDynamicAsset;

    public bool TryApplyScale(AssetHost assetHost, EvilHopScaleContext context)
    {
        var evil = assetHost.EvilHopAsset;
        var numFactor = context.NumFactor;

        if (evil is DuplicatorAsset dupc)
        {
            if (dupc.Template == null)
                return false;

            dupc.Template.Position *= numFactor;
            return true;
        }

        if (evil is LightAsset light)
        {
            light.Position *= numFactor;
            return true;
        }

        if (evil is ZipLineAsset zlin)
        {
            zlin.Position *= numFactor;
            return true;
        }

        if (evil is RingDynamicAsset ring)
        {
            ring.Physical.Location *= numFactor;
            return true;
        }

        if (evil is EnemySBDynamicAsset enemySb)
        {
            enemySb.Position *= numFactor;
            return true;
        }

        if (evil is EnemyIN2DynamicAsset enemyIn2)
        {
            enemyIn2.Position *= numFactor;
            return true;
        }

        if (evil is EnemyRATSDynamicAsset enemyRats)
        {
            enemyRats.Position *= numFactor;
            return true;
        }

        if (evil is CameraAsset camera)
        {
            camera.Position *= numFactor;
            return true;
        }

        if (evil is MarkerAsset marker)
        {
            marker.Position *= numFactor;
            return true;
        }

        if (evil is PointerDynamicAsset pointer)
        {
            pointer.Position *= numFactor;
            return true;
        }

        if (evil is CameraPresetDynamicAsset camPreset)
        {
            camPreset.Physical.Location *= numFactor;
            return true;
        }

        if (evil is ContextObjectSpringboardDynamicAsset springboard)
        {
            springboard.Physical.Position *= numFactor;
            return true;
        }

        if (evil is FreezableObjectDynamicAsset freezable)
        {
            freezable.Physical.Position *= numFactor;
            return true;
        }

        if (evil is INPickupDynamicAsset inPickup)
        {
            inPickup.Physical.Position *= numFactor;
            return true;
        }

        if (evil is InteractionSwitchLeverDynamicAsset lever)
        {
            lever.Physical.Position *= numFactor;
            return true;
        }

        if (evil is InterestPointerDynamicAsset interestPointer)
        {
            interestPointer.Physical.Position *= numFactor;
            return true;
        }

        if (evil is VentDynamicAsset vent)
        {
            vent.Physical.Location *= numFactor;
            return true;
        }

        if (evil is TrainCarDynamicAsset trainCar)
        {
            trainCar.Position *= numFactor;
            return true;
        }

        if (evil is CarryingCarryableObjectDynamicAsset carryable)
        {
            carryable.Position *= numFactor;
            return true;
        }

        if (evil is HUDCompassObjectDynamicAsset compassObj)
        {
            compassObj.Physical.Location *= numFactor;
            return true;
        }

        if (evil is IncrediblesIconDynamicAsset icon)
        {
            icon.Physical.Position *= numFactor;
            return true;
        }

        if (evil is NPCCoverPointDynamicAsset coverPoint)
        {
            coverPoint.Physical.Location *= numFactor;
            return true;
        }

        return false;
    }
}
