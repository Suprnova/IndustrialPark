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

    protected DriverEntityReference? driver;
    protected bool driverUseRotation;
    protected Vector3 uvTransSpeed;
    protected double localFrameCounter = -1;
    private AssetRenderer cachedDriverRenderer;
    private int cachedDriverRendererVersion = -1;
    private uint cachedDriverAssetId;
    private IDriverEntityRenderAdapter cachedDriverAdapter;

    public EntityRenderAdapter(EntityAsset entity, AssetRenderer assetRenderer = null, IArchiveContext archiveContext = null)
    {
        this.entity = entity ?? throw new ArgumentNullException(nameof(entity));
        this.assetRenderer = assetRenderer;
        this.archiveContext = archiveContext;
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

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        world = EntityRenderAdapterHelpers.ComputeEntityWorld(
            renderer,
            entity.Model,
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
        boundingBox = EntityRenderAdapterHelpers.CreateEntityBoundingBox(renderer, entity.Model, world);
    }

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawEntity(
            renderer,
            entity.isSelected,
            entity.isInvisible,
            IsAssetHidden(renderer, entity),
            MovementPreview,
            entity.Model,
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
            entity.Model,
            LocalWorld(renderer),
            entity.ColorVector,
            UvAnimOffset,
            entity.isSelected);
    }

    public override bool SpecialBlendMode(SharpRenderer renderer) =>
        EntityRenderAdapterHelpers.HasSpecialBlendMode(renderer, entity.Model);

    public virtual float? GetIntersectionPosition(SharpRenderer renderer, Ray ray) =>
        EntityRenderAdapterHelpers.RaycastModelOrCube(
            renderer,
            ray,
            entity.Model,
            world,
            ref boundingBox,
            ShouldDraw(renderer));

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
        ResolveDriverEntityAdapter(renderer) as EntityRenderAdapter;

    private protected IDriverEntityRenderAdapter ResolveDriverEntityAdapter(SharpRenderer renderer)
    {
        if (!driver.HasValue)
            return null;

        var driverRef = driver.Value;
        var activeAssetRenderer = renderer?.Assets ?? assetRenderer;
        int version = activeAssetRenderer?.RenderAdaptersVersion ?? 0;

        if (cachedDriverAssetId == driverRef.AssetID &&
            ReferenceEquals(cachedDriverRenderer, activeAssetRenderer) &&
            cachedDriverRendererVersion == version &&
            cachedDriverAdapter != null)
        {
            return cachedDriverAdapter;
        }

        IDriverEntityRenderAdapter resolved = activeAssetRenderer != null &&
            activeAssetRenderer.TryGetRenderAdapter(driverRef.AssetID, out var adapter) &&
            adapter is IDriverEntityRenderAdapter driverAdapter
            ? driverAdapter
            : driverRef.CreateFallbackAdapter(activeAssetRenderer, archiveContext);

        cachedDriverAssetId = driverRef.AssetID;
        cachedDriverRenderer = activeAssetRenderer;
        cachedDriverRendererVersion = version;
        cachedDriverAdapter = resolved;
        return resolved;
    }

    protected bool TryBeginDriverTraversal(ref HashSet<uint> visited, out bool ownsVisited, out bool addedSelf)
    {
        ownsVisited = false;
        addedSelf = false;
        if (!driver.HasValue)
            return false;

        if (visited == null)
        {
            visited = EntityRenderAdapterHelpers.RentDriverVisited();
            ownsVisited = true;
        }

        addedSelf = visited.Add(entity.assetID);
        if (visited.Contains(driver.Value.AssetID))
        {
            EndDriverTraversal(visited, ownsVisited, addedSelf);
            ownsVisited = false;
            addedSelf = false;
            return false;
        }

        return true;
    }

    protected void EndDriverTraversal(HashSet<uint> visited, bool ownsVisited, bool addedSelf)
    {
        if (visited == null)
            return;

        if (ownsVisited)
            EntityRenderAdapterHelpers.ReturnDriverVisited(visited);
        else if (addedSelf)
            visited.Remove(entity.assetID);
    }

    public Matrix LocalWorld(SharpRenderer renderer = null) => LocalWorld(renderer, null);

    protected internal virtual Matrix LocalWorld(SharpRenderer renderer, HashSet<uint> visited)
    {
        if (MovementPreview && TryBeginDriverTraversal(ref visited, out bool ownsVisited, out bool addedSelf))
        {
            try
            {
                var driverAdapter = ResolveDriverEntityAdapter(renderer);
                if (driverAdapter != null)
                {
                    return Matrix.Scaling(entity.ScaleVector)
                        * Matrix.RotationYawPitchRoll(entity.YawRadians, entity.PitchRadians, entity.RollRadians)
                        * Matrix.Translation(entity.PositionVector - driver.Value.Position)
                        * (driverUseRotation ? driverAdapter.PlatLocalRotation() : Matrix.Identity)
                        * Matrix.Translation(Vector3.TransformCoordinate(Vector3.Zero, driverAdapter.LocalWorld(renderer, visited)));
                }
            }
            finally
            {
                EndDriverTraversal(visited, ownsVisited, addedSelf);
            }
        }

        return world;
    }

    public override void ResetMovementPreview()
    {
        localFrameCounter = -1;
        FindSurf();
        (driver, driverUseRotation) = FindDriverAsset();
        cachedDriverAssetId = 0;
        cachedDriverRenderer = null;
        cachedDriverRendererVersion = -1;
        cachedDriverAdapter = null;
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
                case EventBFBB.Drivenby:
                    platID = link.TargetAsset;
                    break;
                case EventBFBB.Mount when entity is AssetPKUP:
                    platID = link.ArgumentAsset;
                    break;
                default:
                    continue;
            }
            if (platID != 0 && EntityRenderAdapterHelpers.TryResolveDriverEntity(context, platID, out var driverRef))
            {
                var useRotation = link.FloatParameter1 != 0 || link.EventSendBFBB == EventBFBB.Mount;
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
            if (TryBeginDriverTraversal(ref visited, out bool ownsVisited, out bool addedSelf))
            {
                try
                {
                    var driverAdapter = ResolveDriverEntityAdapter(renderer);
                    if (driverAdapter != null)
                    {
                        return Matrix.Scaling(entity.ScaleVector)
                            * PlatLocalRotation() * PlatLocalTranslation()
                            * Matrix.RotationYawPitchRoll(entity.YawRadians, entity.PitchRadians, entity.RollRadians)
                            * Matrix.Translation(entity.PositionVector - driver.Value.Position)
                            * (driverUseRotation ? driverAdapter.PlatLocalRotation() : Matrix.Identity)
                            * Matrix.Translation(Vector3.TransformCoordinate(Vector3.Zero, driverAdapter.LocalWorld(renderer, visited)));
                    }
                }
                finally
                {
                    EndDriverTraversal(visited, ownsVisited, addedSelf);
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
                if (link.EventSendBFBB == EventBFBB.SetasSkydome && link.TargetAsset.Equals(plat.assetID))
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
