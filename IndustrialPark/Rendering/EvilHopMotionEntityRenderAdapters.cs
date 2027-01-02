using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;

namespace IndustrialPark.Rendering;

public class EvilHopMotionEntityRenderAdapter : EvilHopEntityRenderAdapter
{
    private readonly MotionPreviewEvaluator motionEvaluator = new();
    private EvilHop.Assets.Motion lastObservedMotion;
    private bool hasObservedOrbitParameters;
    private int lastOrbitWidthBits;
    private int lastOrbitHeightBits;
    private int lastOrbitPeriodBits;

    public EvilHopMotionEntityRenderAdapter(
        AssetHost host,
        EvilHop.Assets.EntityAsset entity,
        AssetRenderer assetRenderer = null,
        IArchiveContext archiveContext = null)
        : base(host, entity, assetRenderer, archiveContext)
    {
    }

    private protected override int LocalPreviewGeneration
    {
        get
        {
            SyncOrbitMotionParameters();
            return previewGeneration;
        }
    }

    private void SyncOrbitMotionParameters()
    {
        EvilHop.Assets.Motion currentMotion = ResolveMotion();
        if (!ReferenceEquals(lastObservedMotion, currentMotion))
        {
            lastObservedMotion = currentMotion;
            hasObservedOrbitParameters = false;
            ConfigureMotionEvaluator();
            previewGeneration++;
        }

        if (currentMotion is EntityMotion.Orbit orbit)
        {
            int widthBits = BitConverter.SingleToInt32Bits(orbit.Width);
            int heightBits = BitConverter.SingleToInt32Bits(orbit.Height);
            int periodBits = BitConverter.SingleToInt32Bits(orbit.Period);
            if (!hasObservedOrbitParameters ||
                lastOrbitWidthBits != widthBits ||
                lastOrbitHeightBits != heightBits ||
                lastOrbitPeriodBits != periodBits)
            {
                lastOrbitWidthBits = widthBits;
                lastOrbitHeightBits = heightBits;
                lastOrbitPeriodBits = periodBits;
                hasObservedOrbitParameters = true;
                motionEvaluator.ConfigureOrbit(orbit.Width, orbit.Height, orbit.Period);
                previewGeneration++;
            }
        }
    }

    protected EvilHop.Assets.Motion ResolveMotion() =>
        entity switch
        {
            PlatformAsset plat => plat.Motion,
            ButtonAsset button => button.Motion,
            PendulumAsset pendulum => pendulum.Motion,
            _ => null
        };

    protected bool UsesWorldSpaceMotionTranslation =>
        ResolveMotion() is EntityMotion.ExtendRetract or EntityMotion.MovePoint;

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
        SyncOrbitMotionParameters();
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

    protected override bool UsesPreviewLocalWorld => true;

    private protected override bool TryComputePreviewLocalWorld(
        SharpRenderer renderer,
        HashSet<uint> visited,
        IDriverEntityRenderAdapter driverAdapter,
        out Matrix previewEntityWorld,
        out bool canCache)
    {
        bool usesWorldSpaceMotion = UsesWorldSpaceMotionTranslation;
        Matrix motionTranslation = usesWorldSpaceMotion ? PlatLocalTranslation() : default;

        bool cycleBroken = false;
        if (driverTracker.HasDriver)
        {
            Matrix localTransform;
            Vector3 entityPosition;
            if (usesWorldSpaceMotion)
            {
                localTransform = scaleRotationCache.GetOrCompute(
                    ScaleVector,
                    entity.Angle.X,
                    entity.Angle.Y,
                    entity.Angle.Z);
                entityPosition = motionTranslation.TranslationVector;
            }
            else
            {
                localTransform = Matrix.Scaling(ScaleVector)
                    * PlatLocalRotation() * PlatLocalTranslation()
                    * Matrix.RotationYawPitchRoll(entity.Angle.X, entity.Angle.Y, entity.Angle.Z);
                entityPosition = PositionVector;
            }

            if (driverTracker.TryComputeDrivenLocalWorld(
                host.AssetID,
                renderer,
                visited,
                in localTransform,
                entityPosition,
                out previewEntityWorld,
                out cycleBroken,
                driverAdapter))
            {
                canCache = !cycleBroken;
                return true;
            }
        }

        if (usesWorldSpaceMotion)
        {
            previewEntityWorld = scaleRotationCache.GetOrCompute(
                    ScaleVector,
                    entity.Angle.X,
                    entity.Angle.Y,
                    entity.Angle.Z)
                * motionTranslation;
        }
        else
        {
            previewEntityWorld = Matrix.Scaling(ScaleVector)
                * PlatLocalRotation() * PlatLocalTranslation()
                * Matrix.RotationYawPitchRoll(entity.Angle.X, entity.Angle.Y, entity.Angle.Z)
                * Matrix.Translation(PositionVector);
        }

        canCache = !cycleBroken;
        return true;
    }
}

public sealed class EvilHopPlatEntityRenderAdapter : EvilHopMotionEntityRenderAdapter
{
    private readonly PlatformAsset plat;
    private int? skyDomeOrder;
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

    public override int? SkyDomeOrder => skyDomeOrder;

    private bool IsMovePointPlatform =>
        plat.Physical.PlatformType == PlatformType.MovePoint || plat.Motion is EntityMotion.MovePoint;

    protected override bool UsesDriverForPreview => !IsMovePointPlatform && base.UsesDriverForPreview;

    protected override bool CanUseLocalWorldCache(SharpRenderer renderer) => !(skyDomeOrder != null && renderer?.Camera != null);

    public override void ResetMovementPreview()
    {
        skyDomeOrder = null;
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
                    skyDomeOrder = (int)GetFloatParameter(link.Params, 0);
                    if (GetFloatParameter(link.Params, 1) == 1f)
                        skyBoxUseY = true;
                }
            }
        }
        base.ResetMovementPreview();
    }

    private protected override bool TryComputePreviewLocalWorld(
        SharpRenderer renderer,
        HashSet<uint> visited,
        IDriverEntityRenderAdapter driverAdapter,
        out Matrix previewEntityWorld,
        out bool canCache)
    {
        Matrix basePreview;
        if (IsMovePointPlatform)
        {
            basePreview = scaleRotationCache.GetOrCompute(
                    ScaleVector,
                    plat.Angle.X,
                    plat.Angle.Y,
                    plat.Angle.Z)
                * PlatLocalTranslation();
            canCache = true;
        }
        else if (!base.TryComputePreviewLocalWorld(renderer, visited, driverAdapter, out basePreview, out canCache))
        {
            previewEntityWorld = default;
            canCache = false;
            return false;
        }

        if (skyDomeOrder != null && renderer?.Camera != null)
        {
            Vector3 skyTranslation = renderer.Camera.Position;
            if (!skyBoxUseY)
                skyTranslation.Y = plat.Position.Y;

            previewEntityWorld = basePreview * Matrix.Translation(-PositionVector) * Matrix.Translation(skyTranslation);
            canCache = false;
            return true;
        }

        previewEntityWorld = basePreview;
        return true;
    }

    private static float GetFloatParameter(ImmutableArray<Parameter> parameters, int index)
    {
        if (parameters.IsDefault || index < 0 || index >= parameters.Length)
            return 0f;

        return parameters[index] switch
        {
            FloatParameter fp => fp.Value,
            IntParameter ip => BitConverter.Int32BitsToSingle(ip.Value),
            RawParameter rp when !rp.Bytes.IsDefault && rp.Bytes.Length == 4 =>
                BitConverter.ToSingle(rp.Bytes.AsSpan()),
            _ => 0f
        };
    }
}
