using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;

namespace IndustrialPark;

public class EvilHopMotionEntityRenderAdapter : EvilHopEntityRenderAdapter
{
    private readonly MotionPreviewEvaluator motionEvaluator = new();

    public EvilHopMotionEntityRenderAdapter(
        AssetHost host,
        EvilHop.Assets.EntityAsset entity,
        AssetRenderer assetRenderer = null,
        IArchiveContext archiveContext = null)
        : base(host, entity, assetRenderer, archiveContext)
    {
    }

    protected EvilHop.Assets.Motion ResolveMotion() =>
        entity switch
        {
            PlatformAsset plat => plat.Motion,
            ButtonAsset button => button.Motion,
            PendulumAsset pendulum => pendulum.Motion,
            _ => null
        };

    private void ConfigureMotionEvaluator()
    {
        switch (ResolveMotion())
        {
            case EntityMotion.ExtendRetract extendRetract:
                motionEvaluator.ConfigureExtendRetract(
                    new Vector3(extendRetract.RetractPosition.X, extendRetract.RetractPosition.Y, extendRetract.RetractPosition.Z),
                    new Vector3(extendRetract.ExtendOffset.X, extendRetract.ExtendOffset.Y, extendRetract.ExtendOffset.Z),
                    extendRetract.ExtendTime,
                    extendRetract.ExtendWaitTime,
                    extendRetract.RetractTime,
                    extendRetract.RetractWaitTime);
                break;

            case EntityMotion.Orbit orbit:
                motionEvaluator.ConfigureOrbit(orbit.Width, orbit.Height, orbit.Period);
                break;

            case EntityMotion.MovePoint movePoint:
                motionEvaluator.ConfigureMovePoint(movePoint.MovePointId.Value, movePoint.Speed, PositionVector);
                break;

            case EntityMotion.Mechanism mechanism:
                motionEvaluator.ConfigureMechanism(
                    (EMovementType)(byte)mechanism.Movement,
                    (EMechanismFlags)(byte)mechanism.Loop,
                    (Axis)(byte)mechanism.SlideAxis,
                    mechanism.SlideDistance,
                    mechanism.SlideTime,
                    mechanism.SlideAccelTime,
                    mechanism.SlideDecelTime,
                    (Axis)(byte)mechanism.RotateAxis,
                    mechanism.RotateDistance,
                    mechanism.RotateTime,
                    mechanism.RotateAccelTime,
                    mechanism.RotateDecelTime,
                    mechanism.ReturnDelay,
                    mechanism.PostReturnDelay);
                break;

            case EntityMotion.Pendulum pendulum:
                motionEvaluator.ConfigurePendulum(pendulum.Length, pendulum.Range, pendulum.Period);
                break;

            default:
                motionEvaluator.ConfigureNone();
                break;
        }
    }

    public override void ResetMovementPreview()
    {
        base.ResetMovementPreview();
        ConfigureMotionEvaluator();
        motionEvaluator.Reset(ResolveArchiveContext());
    }

    public override void UpdateMovementPreview(double frames)
    {
        base.UpdateMovementPreview(frames);
        motionEvaluator.Update(frames);
    }

    public Matrix PlatLocalTranslation() => motionEvaluator.PlatLocalTranslation();

    public override Matrix PlatLocalRotation()
    {
        int generation = LocalPreviewGeneration;
        if (platLocalRotationCache.TryGet(generation, out Matrix cached))
            return cached;

        Matrix rotation = motionEvaluator.PlatLocalRotation();
        platLocalRotationCache.Store(generation, in rotation);
        return rotation;
    }

    protected internal override Matrix LocalWorld(SharpRenderer renderer, HashSet<uint> visited)
    {
        if (EntityRenderAdapter.MovementPreview)
        {
            if (TryGetCachedLocalWorld(
                renderer,
                visited,
                out int generation,
                out var activeAssetRenderer,
                out int renderAdaptersVersion,
                out var driverAdapter,
                out int driverGeneration,
                out Matrix cached))
            {
                return cached;
            }

            bool cycleBroken = false;
            if (driverTracker.HasDriver)
            {
                Matrix localTransform = Matrix.Scaling(ScaleVector)
                    * PlatLocalRotation() * PlatLocalTranslation()
                    * Matrix.RotationYawPitchRoll(entity.Angle.X, entity.Angle.Y, entity.Angle.Z);
                if (driverTracker.TryComputeDrivenLocalWorld(
                    host.AssetID,
                    renderer,
                    visited,
                    in localTransform,
                    PositionVector,
                    out Matrix drivenWorld,
                    out cycleBroken,
                    driverAdapter))
                {
                    if (!cycleBroken)
                    {
                        int freshDriverGeneration = driverAdapter?.TransformGeneration ?? 0;
                        cachedWorldVersion++;
                        localWorldCache.Store(
                            generation,
                            activeAssetRenderer,
                            renderAdaptersVersion,
                            driverAdapter,
                            freshDriverGeneration,
                            in drivenWorld);
                    }
                    return drivenWorld;
                }
            }

            Matrix result;
            if (ResolveMotion() is EntityMotion.ExtendRetract)
            {
                result = scaleRotationCache.GetOrCompute(
                        ScaleVector,
                        entity.Angle.X,
                        entity.Angle.Y,
                        entity.Angle.Z)
                    * PlatLocalTranslation();
            }
            else
            {
                result = Matrix.Scaling(ScaleVector)
                    * PlatLocalRotation() * PlatLocalTranslation()
                    * Matrix.RotationYawPitchRoll(entity.Angle.X, entity.Angle.Y, entity.Angle.Z)
                    * Matrix.Translation(PositionVector);
            }

            if (!cycleBroken)
            {
                localWorldCache.Store(
                    generation,
                    activeAssetRenderer,
                    renderAdaptersVersion,
                    driverAdapter,
                    driverGeneration,
                    in result);
            }

            return result;
        }

        return world;
    }
}

public sealed class EvilHopPlatEntityRenderAdapter : EvilHopMotionEntityRenderAdapter
{
    private readonly PlatformAsset plat;
    private bool isSkyBox;
    private bool skyBoxUseY;

    public EvilHopPlatEntityRenderAdapter(
        AssetHost host,
        PlatformAsset plat,
        AssetRenderer assetRenderer = null,
        IArchiveContext archiveContext = null)
        : base(host, plat, assetRenderer, archiveContext)
    {
        this.plat = plat;
    }

    internal override bool IsTransformCacheValid(SharpRenderer renderer, HashSet<uint> visited)
    {
        if (isSkyBox && renderer?.Camera != null)
            return false;

        return base.IsTransformCacheValid(renderer, visited);
    }

    public override void ResetMovementPreview()
    {
        isSkyBox = false;
        skyBoxUseY = false;
        if (plat.Links != null)
        {
            foreach (var link in plat.Links)
            {
                if (link == null)
                    continue;

                var eventSend = (BFBBEvent)link.DestinationEvent;
                if (eventSend == BFBBEvent.SetSkyDome && link.DestinationAssetId.Value == host.AssetID)
                {
                    isSkyBox = true;
                    if (IsEvilHopLinkFloatParamOne(link.Params, 1))
                        skyBoxUseY = true;
                }
            }
        }
        base.ResetMovementPreview();
    }

    protected internal override Matrix LocalWorld(SharpRenderer renderer, HashSet<uint> visited)
    {
        if (EntityRenderAdapter.MovementPreview)
        {
            if (isSkyBox && renderer?.Camera != null)
            {
                Vector3 skyTranslation = renderer.Camera.Position;
                if (!skyBoxUseY)
                    skyTranslation.Y = plat.Position.Y;

                return base.LocalWorld(renderer, visited) * Matrix.Translation(-PositionVector) * Matrix.Translation(skyTranslation);
            }

            if (plat.Physical.PlatformType == PlatformType.MovePoint || plat.Motion is EntityMotion.MovePoint)
            {
                int generation = LocalPreviewGeneration;
                var activeAssetRenderer = driverTracker.ResolveActiveAssetRenderer(renderer);
                int version = activeAssetRenderer?.RenderAdaptersVersion ?? 0;
                if (localWorldCache.TryGet(generation, activeAssetRenderer, version, null, 0, out Matrix cached))
                    return cached;

                Matrix result = scaleRotationCache.GetOrCompute(
                        ScaleVector,
                        plat.Angle.X,
                        plat.Angle.Y,
                        plat.Angle.Z)
                    * PlatLocalTranslation();
                localWorldCache.Store(generation, activeAssetRenderer, version, null, 0, in result);
                return result;
            }

            return base.LocalWorld(renderer, visited);
        }

        return world;
    }

    private static bool IsEvilHopLinkFloatParamOne(ImmutableArray<Parameter> parameters, int index)
    {
        if (parameters.IsDefault || index < 0 || index >= parameters.Length)
            return false;

        return parameters[index] switch
        {
            FloatParameter fp => fp.Value == 1f,
            IntParameter ip => BitConverter.Int32BitsToSingle(ip.Value) == 1f,
            RawParameter rp when !rp.Bytes.IsDefault && rp.Bytes.Length == 4 =>
                BitConverter.ToSingle(rp.Bytes.AsSpan()) == 1f,
            _ => false
        };
    }
}
