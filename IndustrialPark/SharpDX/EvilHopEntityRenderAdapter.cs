using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;

namespace IndustrialPark;

public class EvilHopEntityRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter, IDriverEntityRenderAdapter
{
    protected readonly AssetHost host;
    protected readonly EvilHop.Assets.EntityAsset entity;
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
    private uint cachedMovePointId;
    private bool cachedMvptInitialized;
    private bool hasCachedMvpt;
    private Vector3 cachedMvptPosition;
    private float cachedMvptZoneRadius;

    public EvilHopEntityRenderAdapter(
        AssetHost host,
        EvilHop.Assets.EntityAsset entity,
        AssetRenderer assetRenderer = null,
        IArchiveContext archiveContext = null)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.entity = entity ?? throw new ArgumentNullException(nameof(entity));
        this.assetRenderer = assetRenderer;
        this.archiveContext = archiveContext;
    }

    public static EvilHopEntityRenderAdapter Create(
        AssetHost host,
        EvilHop.Assets.EntityAsset entity,
        AssetRenderer assetRenderer = null,
        IArchiveContext archiveContext = null) =>
        entity switch
        {
            PlatformAsset platform => new EvilHopPlatEntityRenderAdapter(host, platform, assetRenderer, archiveContext),
            ButtonAsset button => new EvilHopMotionEntityRenderAdapter(host, button, assetRenderer, archiveContext),
            PendulumAsset pendulum => new EvilHopMotionEntityRenderAdapter(host, pendulum, assetRenderer, archiveContext),
            PickupAsset pickup => new EvilHopPickupEntityRenderAdapter(host, pickup, assetRenderer, archiveContext),
            NPCAsset npc => new EvilHopNpcEntityRenderAdapter(host, npc, assetRenderer, archiveContext),
            PlayerAsset player => new EvilHopPlayerEntityRenderAdapter(host, player, assetRenderer, archiveContext),
            BoulderAsset boulder => new EvilHopBoulderEntityRenderAdapter(host, boulder, assetRenderer, archiveContext),
            TriggerAsset trigger => new EvilHopTriggerEntityRenderAdapter(host, trigger, assetRenderer, archiveContext),
            UIFontAsset uiFont => new EvilHopUiEntityRenderAdapter(host, uiFont, assetRenderer, archiveContext),
            UIAsset ui => new EvilHopUiEntityRenderAdapter(host, ui, assetRenderer, archiveContext),
            _ => new EvilHopEntityRenderAdapter(host, entity, assetRenderer, archiveContext)
        };

    protected IArchiveContext ResolveArchiveContext() => archiveContext ?? AssetServices.ArchiveContext;

    public AssetHost Host => host;
    public EvilHop.Assets.EntityAsset EvilHopEntity => entity;
    public override uint AssetID => host.AssetID;
    public override object TargetAsset => host;
    public override bool IsSelected => host.IsSelected;
    public override bool IsUIAsset => host.AssetType is AssetType.UI or AssetType.UIFont;

    public Vector3 UvAnimOffset => EntityRenderAdapter.MovementPreview ? uvTransSpeed * (float)localFrameCounter / 60f : Vector3.Zero;

    protected virtual uint ModelAssetId => entity.Physical.ModelId.Value;
    protected Vector3 PositionVector => new(entity.Position.X, entity.Position.Y, entity.Position.Z);
    protected Vector3 ScaleVector => new(entity.Scale.X, entity.Scale.Y, entity.Scale.Z);
    protected Vector4 ColorVector => new(entity.ColorMultiplier.R, entity.ColorMultiplier.G, entity.ColorMultiplier.B, entity.ColorMultiplier.A);

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        world = EntityRenderAdapterHelpers.ComputeEntityWorld(
            renderer,
            ResolveRenderModelId(renderer),
            ScaleVector,
            entity.Angle.X,
            entity.Angle.Y,
            entity.Angle.Z,
            PositionVector);

        CreateBoundingBox(renderer);
        ResetMovementPreview();
    }

    protected virtual uint ResolveRenderModelId(SharpRenderer renderer) => ModelAssetId;

    protected virtual void CreateBoundingBox(SharpRenderer renderer)
    {
        boundingBox = EntityRenderAdapterHelpers.CreateEntityBoundingBox(renderer, ResolveRenderModelId(renderer), world);
    }

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawEntity(
            renderer,
            host.IsSelected,
            host.IsInvisible,
            IsAssetHidden(renderer, host),
            EntityRenderAdapter.MovementPreview,
            ResolveRenderModelId(renderer),
            ref boundingBox);

    public override bool TryGetExportableModel(AssetRenderer renderer, out uint modelAssetId, out string assetName, out Matrix exportWorld)
    {
        modelAssetId = 0;
        assetName = null;
        exportWorld = Matrix.Identity;

        var visibility = renderer?.Visibility ?? AssetVisibilityState.Default;
        if (host.IsInvisible || visibility.IsHidden(host))
            return false;

        modelAssetId = ModelAssetId;
        assetName = host.AssetName;
        exportWorld = world;
        return true;
    }

    public override void Draw(SharpRenderer renderer)
    {
#if DEBUG
        if (host.IsSelected && !renderer.isDrawingSelectionMask)
        {
            renderer.DrawBoundingBox(boundingBox);
            renderer.debugSelectedObjects.Add($"[{host.AssetID:X8}] {host.AssetName}");
        }
#endif
        EntityRenderAdapterHelpers.DrawModelOrCube(
            renderer,
            ResolveRenderModelId(renderer),
            LocalWorld(renderer),
            ColorVector,
            UvAnimOffset,
            host.IsSelected);
    }

    public override bool SpecialBlendMode(SharpRenderer renderer) =>
        EntityRenderAdapterHelpers.HasSpecialBlendMode(renderer, ResolveRenderModelId(renderer));

    public virtual float? GetIntersectionPosition(SharpRenderer renderer, Ray ray) =>
        EntityRenderAdapterHelpers.RaycastModelOrCube(
            renderer,
            ray,
            ResolveRenderModelId(renderer),
            world,
            ref boundingBox,
            ShouldDraw(renderer));

    public override float GetDistanceFrom(Vector3 cameraPosition) =>
        BoundingBoxMath.DistanceToBoundingBoxOrOrigin(cameraPosition, in boundingBox, PositionVector);

    public override float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward) =>
        ComputeBoundingBoxCameraDepth(in boundingBox, cameraPosition, cameraForward);

    public override void UpdateMovementPreview(double frames)
    {
        localFrameCounter += frames;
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
        if (entity is VillainAsset villain)
            CacheMovePointParameters(villain);
    }

    private void CacheMovePointParameters(VillainAsset villain)
    {
        uint movePointId = villain.MovePointId.Value;
        cachedMovePointId = movePointId;
        cachedMvptInitialized = true;
        if (movePointId != 0 &&
            EntityRenderAdapterHelpers.TryResolveMovePointWithRadius(
                ResolveArchiveContext(),
                movePointId,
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

    public virtual Matrix PlatLocalRotation() => Matrix.Identity;

    Matrix IDriverEntityRenderAdapter.LocalWorld(SharpRenderer renderer, HashSet<uint> visited) =>
        LocalWorld(renderer, visited);

    private protected IDriverEntityRenderAdapter ResolveDriverAdapter(SharpRenderer renderer)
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

        addedSelf = visited.Add(host.AssetID);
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
            visited.Remove(host.AssetID);
    }

    public virtual Matrix LocalWorld(SharpRenderer renderer = null) => LocalWorld(renderer, null);

    protected internal virtual Matrix LocalWorld(SharpRenderer renderer, HashSet<uint> visited)
    {
        if (EntityRenderAdapter.MovementPreview && entity is VillainAsset villain)
        {
            uint movePointId = villain.MovePointId.Value;
            if (movePointId != 0)
            {
                if (!cachedMvptInitialized || cachedMovePointId != movePointId)
                    CacheMovePointParameters(villain);

                if (hasCachedMvpt)
                {
                    return Matrix.Scaling(ScaleVector)
                        * Matrix.Translation(cachedMvptPosition)
                        * Matrix.Translation(
                            (float)(cachedMvptZoneRadius * Math.Cos(localFrameCounter * Math.PI / 180f)),
                            0f,
                            (float)(cachedMvptZoneRadius * Math.Sin(localFrameCounter * Math.PI / 180f)));
                }
            }
        }

        if (EntityRenderAdapter.MovementPreview && TryBeginDriverTraversal(ref visited, out bool ownsVisited, out bool addedSelf))
        {
            try
            {
                var driverAdapter = ResolveDriverAdapter(renderer);
                if (driverAdapter != null)
                {
                    return Matrix.Scaling(ScaleVector)
                        * Matrix.RotationYawPitchRoll(entity.Angle.X, entity.Angle.Y, entity.Angle.Z)
                        * Matrix.Translation(PositionVector - driver.Value.Position)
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

    protected (DriverEntityReference? driver, bool useRotation) FindDriverAsset()
    {
        var context = ResolveArchiveContext();
        if (context == null || entity.Links == null)
            return (null, false);

        foreach (var link in entity.Links)
        {
            if (link == null)
                continue;

            var eventSend = (EventBFBB)unchecked((ushort)link.DestinationEvent);
            uint platID;
            switch (eventSend)
            {
                case EventBFBB.Drivenby:
                    platID = link.DestinationAssetId.Value;
                    break;
                case EventBFBB.Mount when entity is PickupAsset:
                    platID = link.ParamWidgetAssetId.Value;
                    break;
                default:
                    continue;
            }

            if (platID != 0 && EntityRenderAdapterHelpers.TryResolveDriverEntity(context, platID, out var driverRef))
            {
                var useRotation = EntityRenderAdapterHelpers.IsEvilHopLinkParamNonZero(link.Params, 0) || eventSend == EventBFBB.Mount;
                return (driverRef, useRotation);
            }
        }

        return (null, false);
    }

    private void FindSurf()
    {
        var context = ResolveArchiveContext();
        uint surfaceId = entity.Physical.SurfaceId.Value;
        if (surfaceId != 0 && EntityRenderAdapterHelpers.TryResolveSurfaceUvSpeed(context, surfaceId, out var speed))
        {
            uvTransSpeed = speed;
            return;
        }

        uvTransSpeed = Vector3.Zero;
    }
}
