using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;

namespace IndustrialPark;

public class EntityRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter, IDriverEntityRenderAdapter
{
    public static bool MovementPreview { get; set; }

    protected readonly EntityAsset entity;
    protected readonly AssetRenderer assetRenderer;
    protected readonly IArchiveContext archiveContext;

    protected Vector3 uvTransSpeed;
    protected double localFrameCounter = -1;
    protected BoundingBox localBoundingBox;
    private protected readonly DriverAttachmentTracker driverTracker;

    public EntityRenderAdapter(EntityAsset entity, AssetRenderer assetRenderer = null, IArchiveContext archiveContext = null)
    {
        this.entity = entity ?? throw new ArgumentNullException(nameof(entity));
        this.assetRenderer = assetRenderer;
        this.archiveContext = archiveContext;
        driverTracker = new DriverAttachmentTracker(assetRenderer, archiveContext, allowFallbackAdapter: true);
    }

    public static EntityRenderAdapter Create(EntityAsset entity, AssetRenderer assetRenderer = null, IArchiveContext archiveContext = null) =>
        entity switch
        {
            AssetPLAT plat => new PlatEntityRenderAdapter(plat, assetRenderer, archiveContext),
            AssetWithMotion motion => new MotionEntityRenderAdapter(motion, assetRenderer, archiveContext),
            AssetPKUP pkup => new PickupEntityRenderAdapter(pkup, assetRenderer, archiveContext),
            AssetNPC npc => new NpcEntityRenderAdapter(npc, assetRenderer, archiveContext),
            AssetVIL vil => new VilEntityRenderAdapter(vil, assetRenderer, archiveContext),
            AssetPLYR plyr => new PlyrEntityRenderAdapter(plyr, assetRenderer, archiveContext),
            AssetTRIG trig => new TrigEntityRenderAdapter(trig, assetRenderer, archiveContext),
            AssetBOUL boul => new BoulEntityRenderAdapter(boul, assetRenderer, archiveContext),
            AssetUI ui => new UiEntityRenderAdapter(ui, assetRenderer, archiveContext),
            _ => new EntityRenderAdapter(entity, assetRenderer, archiveContext)
        };

    protected IArchiveContext ResolveArchiveContext() => archiveContext ?? AssetServices.ArchiveContext;

    public EntityAsset Entity => entity;
    public override uint AssetID => entity.assetID;
    public override object TargetAsset => entity;
    public override bool IsSelected => entity.isSelected;
    public override bool IsUIAsset => entity.assetType is AssetType.UI or AssetType.UIFont;

    public Vector3 UvAnimOffset => MovementPreview ? uvTransSpeed * (float)localFrameCounter / 60f : Vector3.Zero;

    protected virtual uint ResolveRenderModelId(SharpRenderer renderer) => entity.Model;

    internal override void CollectReferencedModelIds(AssetRenderer renderer, List<uint> modelIds) =>
        AddReferencedModelId(modelIds, entity.Model);

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        world = EntityRenderAdapterHelpers.ComputeEntityWorld(
            renderer,
            ResolveRenderModelId(renderer),
            entity.ScaleVector,
            entity.YawRadians,
            entity.PitchRadians,
            entity.RollRadians,
            entity.PositionVector);

        CreateBoundingBox(renderer);
        ResetMovementPreview();
    }

    protected virtual void CreateBoundingBox(SharpRenderer renderer)
    {
        uint modelId = ResolveRenderModelId(renderer);
        EntityRenderAdapterHelpers.CreateEntityBoundingBoxes(
            renderer,
            modelId,
            world,
            out boundingBox,
            out localBoundingBox);
    }

    protected BoundingBox GetPickingBoundingBox(in Matrix pickWorld)
    {
        if (!MovementPreview || !PickingMath.IsValidBoundingBox(in localBoundingBox))
            return boundingBox;

        return BoundingBoxMath.TransformBoundingBox(in localBoundingBox, in pickWorld);
    }

    public override BoundingBox GetPickingBoundingBox(SharpRenderer renderer)
    {
        if (!MovementPreview || !PickingMath.IsValidBoundingBox(in localBoundingBox))
            return boundingBox;

        Matrix pickWorld = LocalWorld(renderer);
        return BoundingBoxMath.TransformBoundingBox(in localBoundingBox, in pickWorld);
    }

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawEntity(
            renderer,
            entity.isSelected,
            entity.isInvisible,
            IsAssetHidden(renderer, entity),
            MovementPreview,
            ResolveRenderModelId(renderer),
            ref boundingBox);

    public override bool TryGetExportableModel(AssetRenderer renderer, out uint modelAssetId, out string assetName, out Matrix exportWorld)
    {
        modelAssetId = 0;
        assetName = null;
        exportWorld = Matrix.Identity;

        var visibility = renderer?.Visibility ?? AssetVisibilityState.Default;
        if (entity.isInvisible || visibility.IsHidden(entity))
            return false;

        modelAssetId = entity.Model;
        assetName = entity.assetName;
        exportWorld = world;
        return true;
    }

#if DEBUG
    protected void DrawDebug(SharpRenderer renderer)
    {
        renderer.DrawBoundingBox(boundingBox);
        renderer.debugSelectedObjects.Add($"[{entity.assetID:X8}] {entity.assetName}");
    }
#endif

    public override void Draw(SharpRenderer renderer)
    {
#if DEBUG
        if (entity.isSelected && !renderer.isDrawingSelectionMask)
            DrawDebug(renderer);
#endif
        EntityRenderAdapterHelpers.DrawModelOrCube(
            renderer,
            ResolveModelAdapter(renderer, ResolveRenderModelId(renderer)),
            LocalWorld(renderer),
            entity.ColorVector,
            UvAnimOffset,
            entity.isSelected);
    }

    public override bool SpecialBlendMode(SharpRenderer renderer) =>
        EntityRenderAdapterHelpers.HasSpecialBlendMode(renderer, ResolveModelAdapter(renderer, ResolveRenderModelId(renderer)));

    public virtual float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (!ShouldDraw(renderer))
            return null;

        Matrix pickWorld = MovementPreview ? LocalWorld(renderer) : world;
        BoundingBox pickBox = GetPickingBoundingBox(in pickWorld);
        return EntityRenderAdapterHelpers.RaycastModelOrCube(
            renderer,
            ray,
            ResolveRenderModelId(renderer),
            pickWorld,
            ref pickBox,
            shouldDraw: true);
    }

    float? IAssetPickAdapter.GetIntersectionPositionAfterBoxCheck(SharpRenderer renderer, Ray ray) =>
        GetIntersectionPositionAfterBoxCheck(renderer, ray);

    internal virtual float? GetIntersectionPositionAfterBoxCheck(SharpRenderer renderer, Ray ray)
    {
        if (!ShouldDraw(renderer))
            return null;

        Matrix pickWorld = MovementPreview ? LocalWorld(renderer) : world;
        return EntityRenderAdapterHelpers.RaycastModelOrCubeAfterBoxCheck(
            renderer,
            ray,
            ResolveRenderModelId(renderer),
            pickWorld,
            shouldDraw: true);
    }

    public override float GetDistanceFrom(Vector3 cameraPosition) =>
        BoundingBoxMath.DistanceToBoundingBoxOrOrigin(cameraPosition, in boundingBox, entity.PositionVector);

    public override float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward) =>
        ComputeBoundingBoxCameraDepth(in boundingBox, cameraPosition, cameraForward);

    public override void UpdateMovementPreview(double frames)
    {
        localFrameCounter += frames;
    }

    public virtual Matrix PlatLocalRotation() => Matrix.Identity;

    Matrix IDriverEntityRenderAdapter.LocalWorld(SharpRenderer renderer, HashSet<uint> visited) =>
        LocalWorld(renderer, visited);

    protected EntityRenderAdapter ResolveDriverAdapter(SharpRenderer renderer) =>
        driverTracker.ResolveAdapter(renderer) as EntityRenderAdapter;

    private protected IDriverEntityRenderAdapter ResolveDriverEntityAdapter(SharpRenderer renderer) =>
        driverTracker.ResolveAdapter(renderer);

    protected bool TryBeginDriverTraversal(ref HashSet<uint> visited, out bool ownsVisited, out bool addedSelf) =>
        driverTracker.TryBeginDriverTraversal(entity.assetID, ref visited, out ownsVisited, out addedSelf);

    protected void EndDriverTraversal(HashSet<uint> visited, bool ownsVisited, bool addedSelf) =>
        DriverAttachmentTracker.EndDriverTraversal(entity.assetID, visited, ownsVisited, addedSelf);

    public Matrix LocalWorld(SharpRenderer renderer = null) => LocalWorld(renderer, null);

    protected internal virtual Matrix LocalWorld(SharpRenderer renderer, HashSet<uint> visited)
    {
        if (MovementPreview && driverTracker.HasDriver)
        {
            Matrix localTransform = Matrix.Scaling(entity.ScaleVector)
                * Matrix.RotationYawPitchRoll(entity.YawRadians, entity.PitchRadians, entity.RollRadians);
            if (driverTracker.TryComputeDrivenLocalWorld(
                entity.assetID,
                renderer,
                visited,
                in localTransform,
                entity.PositionVector,
                out Matrix drivenWorld))
            {
                return drivenWorld;
            }
        }

        return world;
    }

    public override void ResetMovementPreview()
    {
        localFrameCounter = -1;
        FindSurf();
        var (resolvedDriver, useRotation) = FindDriverAsset();
        driverTracker.SetDriver(resolvedDriver, useRotation);
    }

    protected (DriverEntityReference? driver, bool useRotation) FindDriverAsset()
    {
        var context = ResolveArchiveContext();
        if (context == null || entity.RawLinks == null)
            return (null, false);

        foreach (var link in entity.RawLinks)
        {
            uint platID;
            switch (link.EventSendBFBB)
            {
                case BFBBEvent.Drivenby:
                    platID = link.TargetAsset;
                    break;
                case BFBBEvent.Mount when entity is AssetPKUP:
                    platID = link.ArgumentAsset;
                    break;
                default:
                    continue;
            }
            if (platID != 0 && EntityRenderAdapterHelpers.TryResolveDriverEntity(context, platID, out var driverRef))
            {
                var useRotation = link.FloatParameter1 != 0 || link.EventSendBFBB == BFBBEvent.Mount;
                return (driverRef, useRotation);
            }
        }
        return (null, false);
    }

    private void FindSurf()
    {
        var context = ResolveArchiveContext();
        if (entity.Surface != 0 && EntityRenderAdapterHelpers.TryResolveSurfaceUvSpeed(context, entity.Surface, out var speed))
        {
            uvTransSpeed = speed;
            return;
        }
        uvTransSpeed = Vector3.Zero;
    }
}

public class MotionEntityRenderAdapter : EntityRenderAdapter
{
    private readonly AssetWithMotion motionEntity;

    public MotionEntityRenderAdapter(AssetWithMotion entity, AssetRenderer assetRenderer = null, IArchiveContext archiveContext = null)
        : base(entity, assetRenderer, archiveContext)
    {
        motionEntity = entity;
    }

    public override void ResetMovementPreview()
    {
        base.ResetMovementPreview();
        motionEntity.Motion?.Reset(ResolveArchiveContext());
    }

    public override void UpdateMovementPreview(double frames)
    {
        base.UpdateMovementPreview(frames);
        motionEntity.Motion?.Update(frames);
    }

    public Matrix PlatLocalTranslation() => motionEntity.Motion?.PlatLocalTranslation() ?? Matrix.Identity;

    public override Matrix PlatLocalRotation() => motionEntity.Motion?.PlatLocalRotation() ?? Matrix.Identity;

    protected internal override Matrix LocalWorld(SharpRenderer renderer, HashSet<uint> visited)
    {
        if (MovementPreview)
        {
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
                    out Matrix drivenWorld))
                {
                    return drivenWorld;
                }
            }

            if (motionEntity.Motion is Motion_ExtendRetract)
                return Matrix.Scaling(entity.ScaleVector)
                    * Matrix.RotationYawPitchRoll(entity.YawRadians, entity.PitchRadians, entity.RollRadians)
                    * PlatLocalTranslation();

            return Matrix.Scaling(entity.ScaleVector)
                * PlatLocalRotation() * PlatLocalTranslation()
                * Matrix.RotationYawPitchRoll(entity.YawRadians, entity.PitchRadians, entity.RollRadians)
                * Matrix.Translation(entity.PositionVector);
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
                return Matrix.Scaling(plat.ScaleVector)
                    * Matrix.RotationYawPitchRoll(plat.YawRadians, plat.PitchRadians, plat.RollRadians)
                    * PlatLocalTranslation();

            return base.LocalWorld(renderer, visited);
        }

        return world;
    }
}
