using IndustrialPark.Assets;
using SharpDX;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;
using System.Drawing;

namespace IndustrialPark;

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
        boundingBox = EntityRenderAdapterHelpers.CreateEntityBoundingBox(renderer, ResolvePickupModel(renderer), world);
    }

    public override void Draw(SharpRenderer renderer)
    {
        EntityRenderAdapterHelpers.DrawModelOrCube(
            renderer,
            ResolvePickupModel(renderer),
            LocalWorld(renderer),
            pkup.ColorVector,
            UvAnimOffset,
            pkup.isSelected);
    }

    public override bool SpecialBlendMode(SharpRenderer renderer)
    {
        var sceneState = renderer?.SceneState ?? SceneStateService.Default;
        return !sceneState.TryGetPickupModel(pkup.PickReferenceID, out uint modelID) ||
            EntityRenderAdapterHelpers.HasSpecialBlendMode(renderer, modelID);
    }

    public override bool TryGetExportableModel(AssetRenderer renderer, out uint modelAssetId, out string assetName, out Matrix exportWorld)
    {
        modelAssetId = 0;
        assetName = null;
        exportWorld = Matrix.Identity;

        var visibility = renderer?.Visibility ?? AssetVisibilityState.Default;
        if (pkup.isInvisible || visibility.IsHidden(pkup))
            return false;

        var sceneState = renderer?.SceneState ?? SceneStateService.Default;
        if (!sceneState.TryGetPickupModel(pkup.PickReferenceID, out uint resolvedModelId))
            return false;

        modelAssetId = resolvedModelId;
        assetName = pkup.assetName;
        exportWorld = world;
        return true;
    }

    public override Matrix PlatLocalRotation() =>
        Matrix.RotationY((float)localFrameCounter * MathUtil.Pi / 60f);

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
                        return PlatLocalRotation() * Matrix.Scaling(pkup.ScaleVector)
                            * Matrix.RotationYawPitchRoll(pkup.YawRadians, pkup.PitchRadians, pkup.RollRadians)
                            * Matrix.Translation(pkup.PositionVector - driver.Value.Position)
                            * (driverUseRotation ? driverAdapter.PlatLocalRotation() : Matrix.Identity)
                            * Matrix.Translation(Vector3.TransformCoordinate(Vector3.Zero, driverAdapter.LocalWorld(renderer, visited)));
                    }
                }
                finally
                {
                    EndDriverTraversal(visited, ownsVisited, addedSelf);
                }
            }

            return EntityRenderAdapterHelpers.ComputePickupLocalWorld(
                renderer,
                ResolvePickupModel(renderer),
                PlatLocalRotation(),
                pkup.ScaleVector,
                pkup.YawRadians,
                pkup.PitchRadians,
                pkup.RollRadians,
                pkup.PositionVector);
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

        hasDetectionVolume = EntityRenderAdapterHelpers.TryComputeNpcDetectionVolume(
            npc.PositionVector,
            npc.YawRadians,
            npc.ActivateFOV,
            npc.ActivateRadius,
            npc.DetectHeight,
            npc.DetectHeightOffset,
            out detectionWorld,
            out detectionFov);
    }

    public override void Draw(SharpRenderer renderer)
    {
        EntityRenderAdapterHelpers.DrawModelOrCube(
            renderer,
            npc.Model,
            LocalWorld(renderer),
            npc.ColorVector,
            UvAnimOffset,
            npc.isSelected,
            ensureOpaqueAlpha: true);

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
        if (vil.MovePoint != 0 &&
            EntityRenderAdapterHelpers.TryResolveMovePointWithRadius(
                ResolveArchiveContext(),
                vil.MovePoint,
                out var mvptPosition,
                out var mvptZoneRadius))
        {
            hasCachedMvpt = true;
            cachedMvptPosition = mvptPosition;
            cachedMvptZoneRadius = mvptZoneRadius;
            return;
        }

        hasCachedMvpt = false;
        cachedMvptPosition = Vector3.Zero;
        cachedMvptZoneRadius = 0f;
    }

    public override void Draw(SharpRenderer renderer)
    {
        EntityRenderAdapterHelpers.DrawModelOrCube(
            renderer,
            vil.Model,
            LocalWorld(renderer),
            vil.ColorVector,
            UvAnimOffset,
            vil.isSelected);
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
        boundingBox = EntityRenderAdapterHelpers.CreateEntityBoundingBox(
            renderer,
            entity.Model,
            world,
            renderer?.pyramidVertices,
            fallbackScale: 1f);
    }

    public override void Draw(SharpRenderer renderer)
    {
        EntityRenderAdapterHelpers.DrawModelOrPyramid(
            renderer,
            entity.Model,
            LocalWorld(renderer),
            entity.ColorVector,
            UvAnimOffset,
            entity.isSelected,
            ensureOpaqueAlpha: true);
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

        world = EntityRenderAdapterHelpers.ComputeTriggerWorld(
            trig.Shape,
            min,
            max,
            trig.Radius,
            trig.Height,
            pos,
            trig.YawRadians,
            trig.PitchRadians,
            trig.RollRadians);

        pivotWorld = Matrix.Translation(pos);
        CreateBoundingBox(renderer);
    }

    protected override void CreateBoundingBox(SharpRenderer renderer)
    {
        if (trig.Shape == TriggerShape.Sphere)
        {
            boundingSphere = EntityRenderAdapterHelpers.ComputeTriggerSphereBounds(in world, trig.Radius, out boundingBox);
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

    public override bool TryGetExportableModel(AssetRenderer renderer, out uint modelAssetId, out string assetName, out Matrix exportWorld)
    {
        modelAssetId = 0;
        assetName = null;
        exportWorld = Matrix.Identity;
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
        EntityRenderAdapterHelpers.DrawModelOrCube(
            renderer,
            entity.Model,
            LocalWorld(renderer),
            entity.ColorVector,
            UvAnimOffset,
            entity.isSelected,
            ensureOpaqueAlpha: true);
    }
}
