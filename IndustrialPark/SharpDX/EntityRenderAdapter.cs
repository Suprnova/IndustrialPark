using IndustrialPark.Assets;
using SharpDX;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;
using System.Drawing;

namespace IndustrialPark;

public class EntityRenderAdapter : IAssetRenderAdapter, IAssetPickAdapter
{
    public static bool MovementPreview { get; set; }

    protected readonly EntityAsset entity;
    protected readonly AssetRenderer assetRenderer;
    protected readonly IArchiveContext archiveContext;

    protected Matrix world = Matrix.Identity;
    protected BoundingBox boundingBox;
    protected EntityAsset driver;
    protected bool driverUseRotation;
    protected Vector3 uvTransSpeed;
    protected double localFrameCounter = -1;
    private AssetRenderer cachedDriverRenderer;
    private int cachedDriverRendererVersion = -1;
    private EntityAsset cachedDriverAsset;
    private EntityRenderAdapter cachedDriverAdapter;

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
    public uint AssetID => entity.assetID;
    public object TargetAsset => entity;
    public bool IsSelected => entity.isSelected;
    public bool IsJsp => false;
    public virtual bool IsWidget => false;
    public virtual bool IsUI => false;
    public virtual float UiSortZ => 0f;
    public virtual bool IsUIAsset => entity.assetType is AssetType.UI or AssetType.UIFont;
    public Matrix World => world;

    public Vector3 UvAnimOffset => MovementPreview ? uvTransSpeed * (float)localFrameCounter / 60f : Vector3.Zero;

    public virtual void CalculateTransformation(SharpRenderer renderer)
    {
        var modelAdapter = renderer?.Assets?.GetModelAdapter(entity.Model);
        world = (modelAdapter != null ? modelAdapter.TransformMatrix : Matrix.Identity)
            * Matrix.Scaling(entity.ScaleVector)
            * Matrix.RotationYawPitchRoll(entity.YawRadians, entity.PitchRadians, entity.RollRadians)
            * Matrix.Translation(entity.PositionVector);

        CreateBoundingBox(renderer);
        ResetMovementPreview();
    }

    protected virtual void CreateBoundingBox(SharpRenderer renderer)
    {
        var model = renderer?.Assets?.GetModelFromRenderingDictionary(entity.Model);
        boundingBox = RenderGeometryMath.CreateBoundingBox(
            model?.vertexListG ?? renderer?.cubeVertices,
            world,
            model != null ? 1f : 0.5f);
    }

    public virtual bool ShouldDraw(SharpRenderer renderer)
    {
        if (entity.isSelected)
            return true;
        if (renderer?.Visibility?.IsHidden(entity) ?? AssetVisibilityState.Default.IsHidden(entity))
            return false;
        if (entity.isInvisible)
            return false;
        if (MovementPreview)
            return true;
        var sceneState = renderer?.SceneState;
        if (sceneState != null && sceneState.RenderBasedOnLodt && GetDistanceFrom(renderer.Camera.Position) > sceneState.GetMaxDistance(entity.Model))
            return false;

        return renderer.frustum.Intersects(ref boundingBox);
    }

    public virtual bool TryGetExportableModel(AssetRenderer renderer, out uint modelAssetId, out string assetName, out Matrix world)
    {
        modelAssetId = 0;
        assetName = null;
        world = Matrix.Identity;

        var visibility = renderer?.Visibility ?? AssetVisibilityState.Default;
        if (entity.isInvisible || visibility.IsHidden(entity))
            return false;

        modelAssetId = entity.Model;
        assetName = entity.assetName;
        world = this.world;
        return true;
    }

#if DEBUG
    protected void DrawDebug(SharpRenderer renderer)
    {
        renderer.DrawBoundingBox(boundingBox);
        renderer.debugSelectedObjects.Add($"[{entity.assetID:X8}] {entity.assetName}");
    }
#endif

    public virtual void Draw(SharpRenderer renderer)
    {
#if DEBUG
        if (entity.isSelected && !renderer.isDrawingSelectionMask)
            DrawDebug(renderer);
#endif
        var modelAdapter = renderer.Assets.GetModelAdapter(entity.Model);
        if (modelAdapter != null)
            modelAdapter.Draw(renderer, LocalWorld(renderer), entity.ColorVector, UvAnimOffset, entity.isSelected);
        else
            renderer.DrawCube(LocalWorld(renderer), entity.isSelected);
    }

    public virtual bool SpecialBlendMode(SharpRenderer renderer)
    {
        var modelAdapter = renderer?.Assets?.GetModelAdapter(entity.Model);
        return modelAdapter == null || modelAdapter.SpecialBlendMode(renderer);
    }

    public virtual float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ShouldDraw(renderer) && ray.Intersects(ref boundingBox))
        {
            var model = renderer?.Assets?.GetModelFromRenderingDictionary(entity.Model);
            if (model != null)
            {
                return PickingMath.RaycastTransformedAtomics(
                    ray,
                    world,
                    model.vertexListG,
                    model.triangleList,
                    model.atomicBounds);
            }

            return RenderGeometryMath.TriangleIntersection(
                ray,
                renderer?.cubeTriangles,
                renderer?.cubeVertices,
                world);
        }
        return null;
    }

    public BoundingBox GetBoundingBox() => boundingBox;

    public virtual float GetDistanceFrom(Vector3 cameraPosition) =>
        BoundingBoxMath.DistanceToBoundingBoxOrOrigin(cameraPosition, in boundingBox, entity.PositionVector);

    public virtual float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward)
    {
        Vector3 center = (boundingBox.Minimum + boundingBox.Maximum) * 0.5f;
        return Vector3.Dot(center - cameraPosition, cameraForward);
    }

    public virtual void UpdateMovementPreview(double frames)
    {
        localFrameCounter += frames;
    }

    public virtual Matrix PlatLocalRotation() => Matrix.Identity;

    protected EntityRenderAdapter ResolveDriverAdapter(SharpRenderer renderer)
    {
        if (driver == null)
            return null;

        var activeAssetRenderer = renderer?.Assets ?? assetRenderer;
        int version = activeAssetRenderer?.RenderAdaptersVersion ?? 0;

        if (ReferenceEquals(cachedDriverAsset, driver) &&
            ReferenceEquals(cachedDriverRenderer, activeAssetRenderer) &&
            cachedDriverRendererVersion == version &&
            cachedDriverAdapter != null)
        {
            return cachedDriverAdapter;
        }

        EntityRenderAdapter resolved = activeAssetRenderer != null &&
            activeAssetRenderer.TryGetRenderAdapter(driver.assetID, out var adapter) &&
            adapter is EntityRenderAdapter entityAdapter
            ? entityAdapter
            : Create(driver, activeAssetRenderer, archiveContext);

        cachedDriverAsset = driver;
        cachedDriverRenderer = activeAssetRenderer;
        cachedDriverRendererVersion = version;
        cachedDriverAdapter = resolved;
        return resolved;
    }

    protected bool TryBeginDriverTraversal(ref HashSet<uint> visited)
    {
        if (driver == null)
            return false;

        visited ??= new HashSet<uint>();
        visited.Add(entity.assetID);
        return !visited.Contains(driver.assetID);
    }

    public Matrix LocalWorld(SharpRenderer renderer = null) => LocalWorld(renderer, null);

    protected internal virtual Matrix LocalWorld(SharpRenderer renderer, HashSet<uint> visited)
    {
        if (MovementPreview && TryBeginDriverTraversal(ref visited))
        {
            var driverAdapter = ResolveDriverAdapter(renderer);
            return Matrix.Scaling(entity.ScaleVector)
                * Matrix.RotationYawPitchRoll(entity.YawRadians, entity.PitchRadians, entity.RollRadians)
                * Matrix.Translation(entity.PositionVector - driver.PositionVector)
                * (driverUseRotation ? driverAdapter.PlatLocalRotation() : Matrix.Identity)
                * Matrix.Translation(Vector3.TransformCoordinate(Vector3.Zero, driverAdapter.LocalWorld(renderer, visited)));
        }

        return world;
    }

    public virtual void ResetMovementPreview()
    {
        localFrameCounter = -1;
        FindSurf();
        (driver, driverUseRotation) = FindDriverAsset();
        cachedDriverAsset = null;
        cachedDriverRenderer = null;
        cachedDriverRendererVersion = -1;
        cachedDriverAdapter = null;
    }

    protected (EntityAsset driver, bool useRotation) FindDriverAsset()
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
            if (platID != 0 && context.TryGetAsset<EntityAsset>(platID, out var driverEntity))
            {
                var useRotation = link.FloatParameter1 != 0 || link.EventSendBFBB == EventBFBB.Mount;
                return (driverEntity, useRotation);
            }
        }
        return (null, false);
    }

    private void FindSurf()
    {
        var context = ResolveArchiveContext();
        if (entity.Surface != 0 && context != null && context.TryGetAsset<AssetSURF>(entity.Surface, out var surf))
        {
            uvTransSpeed = new Vector3(surf.zSurfUVFX.TransSpeed_X, surf.zSurfUVFX.TransSpeed_Y, surf.zSurfUVFX.TransSpeed_Z);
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
            if (TryBeginDriverTraversal(ref visited))
            {
                var driverAdapter = ResolveDriverAdapter(renderer);
                return Matrix.Scaling(entity.ScaleVector)
                    * PlatLocalRotation() * PlatLocalTranslation()
                    * Matrix.RotationYawPitchRoll(entity.YawRadians, entity.PitchRadians, entity.RollRadians)
                    * Matrix.Translation(entity.PositionVector - new Vector3(driver.PositionX, driver.PositionY, driver.PositionZ))
                    * (driverUseRotation ? driverAdapter.PlatLocalRotation() : Matrix.Identity)
                    * Matrix.Translation(Vector3.TransformCoordinate(Vector3.Zero, driverAdapter.LocalWorld(renderer, visited)));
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

public sealed class PickupEntityRenderAdapter : EntityRenderAdapter
{
    private readonly AssetPKUP pkup;

    public PickupEntityRenderAdapter(AssetPKUP entity, AssetRenderer assetRenderer = null, IArchiveContext archiveContext = null)
        : base(entity, assetRenderer, archiveContext)
    {
        pkup = entity;
    }

    private uint ResolvePickupModel(SharpRenderer renderer)
    {
        var sceneState = renderer?.SceneState ?? SceneStateService.Default;
        return sceneState.TryGetPickupModel(pkup.PickReferenceID, out uint modelId) ? modelId : 0;
    }

    protected override void CreateBoundingBox(SharpRenderer renderer)
    {
        var model = renderer?.Assets?.GetModelFromRenderingDictionary(ResolvePickupModel(renderer));
        boundingBox = RenderGeometryMath.CreateBoundingBox(
            model?.vertexListG ?? renderer?.cubeVertices,
            world,
            model != null ? 1f : 0.5f);
    }

    public override void Draw(SharpRenderer renderer)
    {
        var modelAdapter = renderer.Assets.GetModelAdapter(ResolvePickupModel(renderer));
        if (modelAdapter != null)
            modelAdapter.Draw(renderer, LocalWorld(renderer), pkup.ColorVector, UvAnimOffset, pkup.isSelected);
        else
            renderer.DrawCube(LocalWorld(renderer), pkup.isSelected);
    }

    public override bool SpecialBlendMode(SharpRenderer renderer)
    {
        var sceneState = renderer?.SceneState ?? SceneStateService.Default;
        return !sceneState.TryGetPickupModel(pkup.PickReferenceID, out uint modelID) ||
            renderer?.Assets?.GetModelAdapter(modelID) is not IModelResourceAdapter value ||
            value.SpecialBlendMode(renderer);
    }

    public override bool TryGetExportableModel(AssetRenderer renderer, out uint modelAssetId, out string assetName, out Matrix world)
    {
        modelAssetId = 0;
        assetName = null;
        world = Matrix.Identity;

        var visibility = renderer?.Visibility ?? AssetVisibilityState.Default;
        if (pkup.isInvisible || visibility.IsHidden(pkup))
            return false;

        var sceneState = renderer?.SceneState ?? SceneStateService.Default;
        if (!sceneState.TryGetPickupModel(pkup.PickReferenceID, out uint resolvedModelId))
            return false;

        modelAssetId = resolvedModelId;
        assetName = pkup.assetName;
        world = this.world;
        return true;
    }

    public override Matrix PlatLocalRotation() =>
        Matrix.RotationY((float)localFrameCounter * MathUtil.Pi / 60f);

    protected internal override Matrix LocalWorld(SharpRenderer renderer, HashSet<uint> visited)
    {
        if (MovementPreview)
        {
            if (TryBeginDriverTraversal(ref visited))
            {
                var driverAdapter = ResolveDriverAdapter(renderer);
                return PlatLocalRotation() * Matrix.Scaling(pkup.ScaleVector)
                    * Matrix.RotationYawPitchRoll(pkup.YawRadians, pkup.PitchRadians, pkup.RollRadians)
                    * Matrix.Translation(pkup.PositionVector - new Vector3(driver.PositionX, driver.PositionY, driver.PositionZ))
                    * (driverUseRotation ? driverAdapter.PlatLocalRotation() : Matrix.Identity)
                    * Matrix.Translation(Vector3.TransformCoordinate(Vector3.Zero, driverAdapter.LocalWorld(renderer, visited)));
            }

            return PlatLocalRotation()
                * Matrix.Scaling(pkup.ScaleVector)
                * Matrix.RotationYawPitchRoll(pkup.YawRadians, pkup.PitchRadians, pkup.RollRadians)
                * Matrix.Translation(pkup.PositionVector);
        }

        return world;
    }
}

public sealed class NpcEntityRenderAdapter : EntityRenderAdapter
{
    private readonly AssetNPC npc;
    private Matrix detectionWorld;
    private float detectionFov;
    private bool hasDetectionVolume;

    public NpcEntityRenderAdapter(AssetNPC entity, AssetRenderer assetRenderer = null, IArchiveContext archiveContext = null)
        : base(entity, assetRenderer, archiveContext)
    {
        npc = entity;
    }

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        base.CalculateTransformation(renderer);

        float fov = npc.ActivateFOV;
        float radius = npc.ActivateRadius;
        float height = npc.DetectHeight;
        float offset = npc.DetectHeightOffset;
        Vector3 pos = npc.PositionVector;
        float yaw = npc.YawRadians;

        hasDetectionVolume = float.IsFinite(fov) && fov > 0 &&
            float.IsFinite(radius) && radius != 0 &&
            float.IsFinite(height) && height > 0 && float.IsFinite(offset) &&
            float.IsFinite(yaw) && float.IsFinite(pos.X) &&
            float.IsFinite(pos.Y) && float.IsFinite(pos.Z);
        if (hasDetectionVolume)
        {
            detectionFov = Math.Min(fov, 360f);
            detectionWorld = AssetNPC.DetectionVolumeWorld(pos, yaw, radius, height, offset);
        }
    }

    public override void Draw(SharpRenderer renderer)
    {
        Vector4 color = npc.ColorVector;
        color.W = color.W == 0f ? 1f : color.W;

        var modelAdapter = renderer.Assets.GetModelAdapter(npc.Model);
        if (modelAdapter != null)
            modelAdapter.Draw(renderer, LocalWorld(renderer), color, UvAnimOffset, npc.isSelected);
        else
            renderer.DrawCube(LocalWorld(renderer), npc.isSelected);

        if (npc.isSelected && !renderer.isDrawingSelectionMask && hasDetectionVolume)
            renderer.DrawDetectionSector(detectionWorld, detectionFov);
    }
}

public sealed class VilEntityRenderAdapter : EntityRenderAdapter
{
    private readonly AssetVIL vil;
    private bool cachedMvptInitialized;
    private uint cachedMovePointId;
    private bool hasCachedMvpt;
    private Vector3 cachedMvptPosition;
    private float cachedMvptZoneRadius;

    public VilEntityRenderAdapter(AssetVIL entity, AssetRenderer assetRenderer = null, IArchiveContext archiveContext = null)
        : base(entity, assetRenderer, archiveContext)
    {
        vil = entity;
    }

    public override void ResetMovementPreview()
    {
        base.ResetMovementPreview();
        CacheMovePointParameters();
    }

    private void CacheMovePointParameters()
    {
        cachedMovePointId = vil.MovePoint;
        cachedMvptInitialized = true;
        if (vil.MovePoint != 0)
        {
            AssetMVPT mvpt = FindMVPT(out bool found);
            if (found)
            {
                hasCachedMvpt = true;
                cachedMvptPosition = new Vector3(mvpt.PositionX, mvpt.PositionY, mvpt.PositionZ);
                cachedMvptZoneRadius = mvpt.ZoneRadius;
                return;
            }
        }

        hasCachedMvpt = false;
        cachedMvptPosition = Vector3.Zero;
        cachedMvptZoneRadius = 0f;
    }

    public override void Draw(SharpRenderer renderer)
    {
        var modelAdapter = renderer.Assets.GetModelAdapter(vil.Model);
        if (modelAdapter != null)
            modelAdapter.Draw(renderer, LocalWorld(renderer), vil.ColorVector, UvAnimOffset, vil.isSelected);
        else
            renderer.DrawCube(LocalWorld(renderer), vil.isSelected);
    }

    protected internal override Matrix LocalWorld(SharpRenderer renderer, HashSet<uint> visited)
    {
        if (MovementPreview && vil.MovePoint != 0)
        {
            if (!cachedMvptInitialized || cachedMovePointId != vil.MovePoint)
                CacheMovePointParameters();

            if (hasCachedMvpt)
            {
                return Matrix.Scaling(vil.ScaleVector)
                    * Matrix.Translation(cachedMvptPosition)
                    * Matrix.Translation(
                        (float)(cachedMvptZoneRadius * Math.Cos(localFrameCounter * Math.PI / 180f)),
                        0f,
                        (float)(cachedMvptZoneRadius * Math.Sin(localFrameCounter * Math.PI / 180f)));
            }
        }

        return base.LocalWorld(renderer, visited);
    }

    private AssetMVPT FindMVPT(out bool found)
    {
        var context = ResolveArchiveContext();
        if (context != null && context.TryGetAsset<AssetMVPT>(vil.MovePoint, out var mvpt))
            return FindMVPTWithRadius(context, mvpt, out found, [vil.MovePoint]);

        found = false;
        return null;
    }

    internal static AssetMVPT FindMVPTWithRadius(IArchiveContext context, AssetMVPT mvpt, out bool found, List<uint> visited)
    {
        if (mvpt != null)
        {
            if (mvpt.ZoneRadius != -1f)
            {
                found = true;
                return mvpt;
            }
            if (mvpt.NextMovePoints != null)
            {
                foreach (AssetID assetID in mvpt.NextMovePoints)
                {
                    if (context.TryGetAsset<AssetMVPT>(assetID, out var nextMvpt) && !visited.Contains(nextMvpt.assetID))
                    {
                        visited.Add(nextMvpt.assetID);
                        var result = FindMVPTWithRadius(context, nextMvpt, out found, visited);
                        if (found)
                            return result;
                    }
                }
            }
        }
        found = false;
        return null;
    }
}

public sealed class PlyrEntityRenderAdapter : EntityRenderAdapter
{
    public PlyrEntityRenderAdapter(AssetPLYR entity, AssetRenderer assetRenderer = null, IArchiveContext archiveContext = null)
        : base(entity, assetRenderer, archiveContext)
    {
    }

    protected override void CreateBoundingBox(SharpRenderer renderer)
    {
        var model = renderer?.Assets?.GetModelFromRenderingDictionary(entity.Model);
        boundingBox = RenderGeometryMath.CreateBoundingBox(
            model == null ? renderer?.pyramidVertices : model.vertexListG,
            world);
    }

    public override void Draw(SharpRenderer renderer)
    {
        Vector4 color = entity.ColorVector;
        color.W = color.W == 0f ? 1f : color.W;

        var modelAdapter = renderer.Assets.GetModelAdapter(entity.Model);
        if (modelAdapter != null)
            modelAdapter.Draw(renderer, LocalWorld(renderer), color, UvAnimOffset, entity.isSelected);
        else
            renderer.DrawPyramid(LocalWorld(renderer), entity.isSelected, 1f);
    }
}

public sealed class TrigEntityRenderAdapter : EntityRenderAdapter
{
    private readonly AssetTRIG trig;
    private BoundingSphere boundingSphere;
    private Matrix pivotWorld;

    public TrigEntityRenderAdapter(AssetTRIG entity, AssetRenderer assetRenderer = null, IArchiveContext archiveContext = null)
        : base(entity, assetRenderer, archiveContext)
    {
        trig = entity;
    }

    public override bool IsWidget => true;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        Vector3 min = new Vector3(trig.MinimumX, trig.MinimumY, trig.MinimumZ);
        Vector3 max = new Vector3(trig.MaximumX, trig.MaximumY, trig.MaximumZ);
        Vector3 pos = trig.PositionVector;

        if (trig.Shape == TriggerShape.Box)
        {
            Vector3 boxSize = max - min;
            Vector3 midPos = (min + max) / 2f;

            world = Matrix.Scaling(boxSize)
                * Matrix.Translation(midPos)
                * Matrix.Translation(-pos)
                * Matrix.RotationYawPitchRoll(trig.YawRadians, trig.PitchRadians, trig.RollRadians)
                * Matrix.Translation(pos);
        }
        else if (trig.Shape == TriggerShape.Sphere)
        {
            world = Matrix.Scaling(trig.Radius * 2f)
                * Matrix.Translation(min)
                * Matrix.Translation(-pos)
                * Matrix.RotationYawPitchRoll(trig.YawRadians, trig.PitchRadians, trig.RollRadians)
                * Matrix.Translation(pos);
        }
        else
        {
            world = Matrix.Scaling(trig.Radius * 2f, trig.Height * 2f, trig.Radius * 2f)
                * Matrix.Translation(min)
                * Matrix.Translation(-pos)
                * Matrix.RotationYawPitchRoll(trig.YawRadians, trig.PitchRadians, trig.RollRadians)
                * Matrix.Translation(pos);
        }

        pivotWorld = Matrix.Translation(pos);
        CreateBoundingBox(renderer);
    }

    protected override void CreateBoundingBox(SharpRenderer renderer)
    {
        if (trig.Shape == TriggerShape.Sphere)
        {
            boundingSphere = new BoundingSphere(new Vector3(trig.MinimumX, trig.MinimumY, trig.MinimumZ), trig.Radius);
            boundingBox = BoundingBox.FromSphere(boundingSphere);
        }
        else
        {
            boundingBox = RenderGeometryMath.CreateBoundingBox(
                trig.Shape == TriggerShape.Box ? renderer?.cubeVertices : renderer?.cylinderVertices,
                world);
        }
    }

    public override void Draw(SharpRenderer renderer)
    {
        if (trig.Shape == TriggerShape.Box)
            renderer.DrawCube(world, trig.isSelected, 1f);
        else if (trig.Shape == TriggerShape.Sphere)
            renderer.DrawSphere(boundingSphere, trig.isSelected, renderer.trigColor);
        else
            renderer.DrawCylinder(world, trig.isSelected, renderer.trigColor);

        if (trig.isSelected)
            renderer.DrawCube(pivotWorld, trig.isSelected);
    }

    public override bool SpecialBlendMode(SharpRenderer renderer) => true;

    public override bool TryGetExportableModel(AssetRenderer renderer, out uint modelAssetId, out string assetName, out Matrix world)
    {
        modelAssetId = 0;
        assetName = null;
        world = Matrix.Identity;
        return false;
    }

    public override float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (!ShouldDraw(renderer))
            return null;

        if (trig.Shape == TriggerShape.Box)
        {
            if (ray.Intersects(ref boundingBox))
                return RenderGeometryMath.TriangleIntersection(ray, renderer?.cubeTriangles, renderer?.cubeVertices, world);
        }
        else if (trig.Shape == TriggerShape.Sphere)
        {
            if (ray.Intersects(ref boundingSphere))
                return RenderGeometryMath.TriangleIntersection(ray, renderer?.sphereTriangles, renderer?.sphereVertices, world);
        }
        else
        {
            if (ray.Intersects(ref boundingBox))
                return RenderGeometryMath.TriangleIntersection(ray, renderer?.cylinderTriangles, renderer?.cylinderVertices, world);
        }

        return null;
    }

    public override float GetDistanceFrom(Vector3 cameraPosition)
    {
        if (trig.Shape == TriggerShape.Sphere)
            return Vector3.Distance(cameraPosition, boundingSphere.Center) - boundingSphere.Radius;

        return base.GetDistanceFrom(cameraPosition);
    }
}

public sealed class BoulEntityRenderAdapter : EntityRenderAdapter
{
    public BoulEntityRenderAdapter(AssetBOUL entity, AssetRenderer assetRenderer = null, IArchiveContext archiveContext = null)
        : base(entity, assetRenderer, archiveContext)
    {
    }

    public override void Draw(SharpRenderer renderer)
    {
        Vector4 color = entity.ColorVector;
        color.W = color.W == 0f ? 1f : color.W;

        var modelAdapter = renderer.Assets.GetModelAdapter(entity.Model);
        if (modelAdapter != null)
            modelAdapter.Draw(renderer, LocalWorld(renderer), color, UvAnimOffset, entity.isSelected);
        else
            renderer.DrawCube(LocalWorld(renderer), entity.isSelected);
    }
}

public sealed class UiEntityRenderAdapter : EntityRenderAdapter, IGpuResourceOwner
{
    private readonly AssetUI ui;
#if DEBUG
    private ShaderResourceView image;
    private string text;
#endif

    public UiEntityRenderAdapter(AssetUI entity, AssetRenderer assetRenderer = null, IArchiveContext archiveContext = null)
        : base(entity, assetRenderer, archiveContext)
    {
        ui = entity;
    }

    public override bool IsUI => true;
    public override float UiSortZ => ui.PositionZ;
    public override bool IsUIAsset => true;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        var modelAdapter = renderer?.Assets?.GetModelAdapter(ui.Model);
        world = modelAdapter != null ? modelAdapter.TransformMatrix : Matrix.Identity;

        if (ui is not AssetUIFT && ui.Texture == 0)
        {
            world *= Matrix.Scaling(ui.ScaleVector)
                * Matrix.Scaling(ui.Width, ui.Height, 1f)
                * Matrix.RotationYawPitchRoll(ui.YawRadians, ui.PitchRadians, ui.RollRadians)
                * Matrix.Translation(ui.PositionX, -ui.PositionY, -ui.PositionZ);
        }
        else
        {
            world *= Matrix.Scaling(ui.Width, ui.Height, 1f)
                * Matrix.Translation(ui.PositionX, -ui.PositionY, -ui.PositionZ);
        }

        CreateBoundingBox(renderer);
    }

    protected override void CreateBoundingBox(SharpRenderer renderer)
    {
        if (ui is not AssetUIFT && ui.Texture == 0)
        {
            base.CreateBoundingBox(renderer);
        }
        else
        {
            var model = renderer?.Assets?.GetModelFromRenderingDictionary(ui.Model);
            boundingBox = RenderGeometryMath.CreateBoundingBox(model?.vertexListG ?? renderer?.planeVertices, world);
        }
    }

    public override void Draw(SharpRenderer renderer)
    {
#if DEBUG
        if (ui is AssetUIFT uift)
        {
            bool found = false;
            var context = ResolveArchiveContext();
            if (context != null && context.TryGetAsset<AssetTEXT>(uift.Text, out var assetText))
            {
                found = true;
                var newText = assetText.Text;
                if (newText != text || image == null || image.IsDisposed)
                {
                    text = newText;
                    Utilities.Dispose(ref image);
                    image = TextureRenderer.CreateTextureFromBitmap(renderer.device.Device, DrawBitmapFromText(uift, text));
                }
            }
            if (!found)
            {
                Utilities.Dispose(ref image);
                text = null;
            }

            renderer.DrawPlaneText(world, uift.isSelected, UvAnimOffset, image);
            return;
        }
#endif
        if (ui is not AssetUIFT && ui.Texture == 0)
            base.Draw(renderer);
        else
            renderer.DrawPlane(world, ui.isSelected, ui.Texture, UvAnimOffset);
    }

#if DEBUG
    private static Bitmap DrawBitmapFromText(AssetUIFT uift, string text)
    {
        var bmp = new Bitmap(uift.Width == 0 ? 1 : uift.Width, uift.Height == 0 ? 1 : uift.Height);
        using var g = Graphics.FromImage(bmp);
        using var font = new Font("Arial", 16);
        using var brush = new SolidBrush(System.Drawing.Color.White);
        g.DrawString(text ?? "", font, brush, new PointF(0, 0));
        return bmp;
    }
#endif

    public override bool ShouldDraw(SharpRenderer renderer)
    {
        if (ui.isSelected)
            return true;
        if (renderer?.Visibility?.IsHidden(ui) ?? AssetVisibilityState.Default.IsHidden(ui))
            return false;
        if (ui.isInvisible)
            return false;
        if (renderer.isDrawingUI)
            return true;

        return renderer.frustum.Intersects(ref boundingBox);
    }

    public override bool SpecialBlendMode(SharpRenderer renderer) => true;

    public override float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ui is not AssetUIFT && ui.Texture == 0)
            return base.GetIntersectionPosition(renderer, ray);

        if (ShouldDraw(renderer) && ray.Intersects(ref boundingBox))
            return RenderGeometryMath.TriangleIntersection(ray, renderer?.planeTriangles, renderer?.planeVertices, world);
        return null;
    }

    public void ReleaseGpuResources()
    {
#if DEBUG
        Utilities.Dispose(ref image);
        text = null;
#endif
    }

    public void RebuildGpuResources(SharpRenderer renderer)
    {
#if DEBUG
        // Clear cached text so the debug UIFT texture is recreated lazily on the new device.
        Utilities.Dispose(ref image);
        text = null;
#endif
    }
}

public sealed class DupcRenderAdapter : IAssetRenderAdapter, IAssetPickAdapter
{
    private readonly AssetDUPC dupc;
    private readonly VilEntityRenderAdapter inner;

    public DupcRenderAdapter(AssetDUPC dupc, AssetRenderer assetRenderer = null, IArchiveContext archiveContext = null)
    {
        this.dupc = dupc ?? throw new ArgumentNullException(nameof(dupc));
        inner = new VilEntityRenderAdapter(dupc.NPC, assetRenderer, archiveContext);
    }

    public uint AssetID => dupc.assetID;
    public object TargetAsset => dupc;
    public bool IsSelected => dupc.isSelected;
    public bool IsJsp => false;
    public bool IsWidget => false;
    public bool IsUI => false;
    public float UiSortZ => 0f;
    public bool IsUIAsset => false;
    public Matrix World => inner.World;

    public void CalculateTransformation(SharpRenderer renderer) => inner.CalculateTransformation(renderer);

    public bool ShouldDraw(SharpRenderer renderer)
    {
        dupc.NPC.isInvisible = dupc.isInvisible;
        dupc.NPC.isSelected = dupc.isSelected;
        return inner.ShouldDraw(renderer);
    }

    public void Draw(SharpRenderer renderer)
    {
        dupc.NPC.isInvisible = dupc.isInvisible;
        dupc.NPC.isSelected = dupc.isSelected;
        inner.Draw(renderer);
    }

    public bool SpecialBlendMode(SharpRenderer renderer) => inner.SpecialBlendMode(renderer);
    public float GetDistanceFrom(Vector3 position) => inner.GetDistanceFrom(position);
    public float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward) => inner.GetCameraDepth(cameraPosition, cameraForward);
    public void UpdateMovementPreview(double frames) => inner.UpdateMovementPreview(frames);
    public void ResetMovementPreview() => inner.ResetMovementPreview();
    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray) => inner.GetIntersectionPosition(renderer, ray);
    public BoundingBox GetBoundingBox() => inner.GetBoundingBox();
}
