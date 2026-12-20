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

    protected internal override Matrix LocalWorld(SharpRenderer renderer, HashSet<uint> visited)
    {
        if (MovementPreview)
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
                Matrix localTransform = Matrix.Scaling(entity.ScaleVector)
                    * PlatLocalRotation() * PlatLocalTranslation()
                    * Matrix.RotationYawPitchRoll(entity.YawRadians, entity.PitchRadians, entity.RollRadians);
                if (driverTracker.TryComputeDrivenLocalWorld(
                    entity.assetID,
                    renderer,
                    visited,
                    in localTransform,
                    entity.PositionVector,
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
            if (motionEntity.Motion is Motion_ExtendRetract)
            {
                result = scaleRotationCache.GetOrCompute(
                        entity.ScaleVector,
                        entity.YawRadians,
                        entity.PitchRadians,
                        entity.RollRadians)
                    * PlatLocalTranslation();
            }
            else
            {
                result = Matrix.Scaling(entity.ScaleVector)
                    * PlatLocalRotation() * PlatLocalTranslation()
                    * Matrix.RotationYawPitchRoll(entity.YawRadians, entity.PitchRadians, entity.RollRadians)
                    * Matrix.Translation(entity.PositionVector);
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

public sealed class PlatEntityRenderAdapter : MotionEntityRenderAdapter
{
    private readonly AssetPLAT plat;
    private bool isSkyBox;
    private bool skyBoxUseY;

    public PlatEntityRenderAdapter(AssetPLAT entity, AssetRenderer assetRenderer = null, IArchiveContext archiveContext = null)
        : base(entity, assetRenderer, archiveContext)
    {
        plat = entity;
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
        if (plat.RawLinks != null)
        {
            foreach (Link link in plat.RawLinks)
            {
                if (link.EventSendBFBB == BFBBEvent.SetSkyDome && link.TargetAsset.Equals(plat.assetID))
                {
                    isSkyBox = true;
                    if (link.FloatParameter2 == 1f)
                        skyBoxUseY = true;
                }
            }
        }
        base.ResetMovementPreview();
    }

    protected internal override Matrix LocalWorld(SharpRenderer renderer, HashSet<uint> visited)
    {
        if (MovementPreview)
        {
            if (isSkyBox && renderer?.Camera != null)
            {
                Vector3 skyTranslation = renderer.Camera.Position;
                if (!skyBoxUseY)
                    skyTranslation.Y = plat.PositionY;

                return base.LocalWorld(renderer, visited) * Matrix.Translation(-plat.PositionVector) * Matrix.Translation(skyTranslation);
            }

            if (plat.PlatformType == PlatType.MovePoint)
            {
                int generation = LocalPreviewGeneration;
                var activeAssetRenderer = driverTracker.ResolveActiveAssetRenderer(renderer);
                int version = activeAssetRenderer?.RenderAdaptersVersion ?? 0;
                if (localWorldCache.TryGet(generation, activeAssetRenderer, version, null, 0, out Matrix cached))
                    return cached;

                Matrix result = scaleRotationCache.GetOrCompute(
                        plat.ScaleVector,
                        plat.YawRadians,
                        plat.PitchRadians,
                        plat.RollRadians)
                    * PlatLocalTranslation();
                localWorldCache.Store(generation, activeAssetRenderer, version, null, 0, in result);
                return result;
            }

            return base.LocalWorld(renderer, visited);
        }

        return world;
    }
}
