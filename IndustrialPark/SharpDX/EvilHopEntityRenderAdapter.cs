using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;

namespace IndustrialPark;

public class EvilHopEntityRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter
{
    protected readonly AssetHost host;
    protected readonly EvilHop.Assets.EntityAsset entity;
    protected readonly AssetRenderer assetRenderer;
    protected readonly IArchiveContext archiveContext;

    protected double localFrameCounter = -1;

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
            PickupAsset pickup => new EvilHopPickupEntityRenderAdapter(host, pickup, assetRenderer, archiveContext),
            NPCAsset npc => new EvilHopNpcEntityRenderAdapter(host, npc, assetRenderer, archiveContext),
            PlayerAsset player => new EvilHopPlayerEntityRenderAdapter(host, player, assetRenderer, archiveContext),
            BoulderAsset boulder => new EvilHopBoulderEntityRenderAdapter(host, boulder, assetRenderer, archiveContext),
            TriggerAsset trigger => new EvilHopTriggerEntityRenderAdapter(host, trigger, assetRenderer, archiveContext),
            UIFontAsset uiFont => new EvilHopUiEntityRenderAdapter(host, uiFont, assetRenderer, archiveContext),
            UIAsset ui => new EvilHopUiEntityRenderAdapter(host, ui, assetRenderer, archiveContext),
            _ => new EvilHopEntityRenderAdapter(host, entity, assetRenderer, archiveContext)
        };

    public AssetHost Host => host;
    public EvilHop.Assets.EntityAsset EvilHopEntity => entity;
    public override uint AssetID => host.AssetID;
    public override object TargetAsset => host;
    public override bool IsSelected => host.IsSelected;
    public override bool IsUIAsset => host.AssetType is AssetType.UI or AssetType.UIFont;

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
            GetDistanceFrom,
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
            Vector3.Zero,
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
    }

    public virtual Matrix LocalWorld(SharpRenderer renderer = null) => world;
}
