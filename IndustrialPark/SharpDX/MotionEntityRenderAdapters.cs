using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;

namespace IndustrialPark;

public class MotionEntityRenderAdapter : EntityRenderAdapter
{
    private readonly AssetWithMotion motionEntity;
    private Motion lastObservedMotion;
    private bool hasObservedOrbitParameters;
    private int lastOrbitWidthBits;
    private int lastOrbitHeightBits;
    private int lastOrbitPeriodBits;

    public MotionEntityRenderAdapter(AssetWithMotion entity, AssetRenderer assetRenderer = null, IArchiveContext archiveContext = null)
        : base(entity, assetRenderer, archiveContext)
    {
        motionEntity = entity;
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
        Motion currentMotion = motionEntity.Motion;
        if (!ReferenceEquals(lastObservedMotion, currentMotion))
        {
            lastObservedMotion = currentMotion;
            hasObservedOrbitParameters = false;
            previewGeneration++;
        }

        if (currentMotion is Motion_Orbit orbit)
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
                previewGeneration++;
            }
        }
    }

    public override void ResetMovementPreview()
    {
        base.ResetMovementPreview();
        motionEntity.Motion?.Reset(ResolveArchiveContext());
        SyncOrbitMotionParameters();
    }

    public override void UpdateMovementPreview(double frames)
    {
        base.UpdateMovementPreview(frames);
        motionEntity.Motion?.Update(frames);
    }

    public Matrix PlatLocalTranslation() => motionEntity.Motion?.PlatLocalTranslation() ?? Matrix.Identity;

    public override Matrix PlatLocalRotation()
    {
        int generation = LocalPreviewGeneration;
        if (platLocalRotationCache.TryGet(generation, out Matrix cached))
            return cached;

        Matrix rotation = motionEntity.Motion?.PlatLocalRotation() ?? Matrix.Identity;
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
        bool cycleBroken = false;
        if (driverTracker.HasDriver)
        {
            Matrix localTransform = Matrix.Scaling(entity.ScaleVector)
                * PlatLocalRotation() * PlatLocalTranslation()
                * Matrix.RotationYawPitchRoll(entity.YawRadians, entity.PitchRadians, entity.RollRadians);
            if (driverTracker.TryComputeDrivenLocalWorld(
                entity.assetID,
                renderer,
                visited,
                in localTransform,
                entity.PositionVector,
                out previewEntityWorld,
                out cycleBroken,
                driverAdapter))
            {
                canCache = !cycleBroken;
                return true;
            }
        }

        if (motionEntity.Motion is Motion_ExtendRetract)
        {
            previewEntityWorld = scaleRotationCache.GetOrCompute(
                    entity.ScaleVector,
                    entity.YawRadians,
                    entity.PitchRadians,
                    entity.RollRadians)
                * PlatLocalTranslation();
        }
        else
        {
            previewEntityWorld = Matrix.Scaling(entity.ScaleVector)
                * PlatLocalRotation() * PlatLocalTranslation()
                * Matrix.RotationYawPitchRoll(entity.YawRadians, entity.PitchRadians, entity.RollRadians)
                * Matrix.Translation(entity.PositionVector);
        }

        canCache = !cycleBroken;
        return true;
    }
}

public sealed class PlatEntityRenderAdapter : MotionEntityRenderAdapter
{
    private readonly AssetPLAT plat;
    private int? skyDomeOrder;
    private bool skyBoxUseY;

    public PlatEntityRenderAdapter(AssetPLAT entity, AssetRenderer assetRenderer = null, IArchiveContext archiveContext = null)
        : base(entity, assetRenderer, archiveContext)
    {
        plat = entity;
    }

    public override int? SkyDomeOrder => skyDomeOrder;

    private bool IsMovePointPlatform => plat.PlatformType == PlatType.MovePoint;

    protected override bool UsesDriverForPreview => !IsMovePointPlatform && base.UsesDriverForPreview;

    protected override bool CanUseLocalWorldCache(SharpRenderer renderer) => !(skyDomeOrder != null && renderer?.Camera != null);

    public override void ResetMovementPreview()
    {
        skyDomeOrder = null;
        skyBoxUseY = false;
        if (plat.RawLinks != null)
        {
            foreach (Link link in plat.RawLinks)
            {
                if (link.EventSendBFBB == BFBBEvent.SetSkyDome && link.TargetAsset.Equals(plat.assetID))
                {
                    skyDomeOrder = (int)link.FloatParameter1;
                    if (link.FloatParameter2 == 1f)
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
        if (skyDomeOrder != null && renderer?.Camera != null)
        {
            if (!base.TryComputePreviewLocalWorld(renderer, visited, driverAdapter, out Matrix basePreview, out _))
            {
                previewEntityWorld = default;
                canCache = false;
                return false;
            }

            Vector3 skyTranslation = renderer.Camera.Position;
            if (!skyBoxUseY)
                skyTranslation.Y = plat.PositionY;

            previewEntityWorld = basePreview * Matrix.Translation(-plat.PositionVector) * Matrix.Translation(skyTranslation);
            canCache = false;
            return true;
        }

        if (IsMovePointPlatform)
        {
            previewEntityWorld = scaleRotationCache.GetOrCompute(
                    plat.ScaleVector,
                    plat.YawRadians,
                    plat.PitchRadians,
                    plat.RollRadians)
                * PlatLocalTranslation();
            canCache = true;
            return true;
        }

        return base.TryComputePreviewLocalWorld(renderer, visited, driverAdapter, out previewEntityWorld, out canCache);
    }
}
