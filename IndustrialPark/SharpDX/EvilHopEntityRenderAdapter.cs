using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;

namespace IndustrialPark;

public class EvilHopEntityRenderAdapter : IAssetRenderAdapter, IAssetPickAdapter
{
    protected readonly AssetHost host;
    protected readonly EvilHop.Assets.EntityAsset entity;
    protected readonly AssetRenderer assetRenderer;
    protected readonly IArchiveContext archiveContext;

    protected Matrix world = Matrix.Identity;
    protected BoundingBox boundingBox;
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
    public uint AssetID => host.AssetID;
    public object TargetAsset => host;
    public bool IsSelected => host.IsSelected;
    public bool IsJsp => false;
    public virtual bool IsWidget => false;
    public virtual bool IsUI => false;
    public virtual float UiSortZ => 0f;
    public virtual bool IsUIAsset => host.AssetType is AssetType.UI or AssetType.UIFont;
    public Matrix World => world;

    protected virtual uint ModelAssetId => entity.Physical.ModelId.Value;
    protected Vector3 PositionVector => new(entity.Position.X, entity.Position.Y, entity.Position.Z);
    protected Vector3 ScaleVector => new(entity.Scale.X, entity.Scale.Y, entity.Scale.Z);
    protected Vector4 ColorVector => new(entity.ColorMultiplier.R, entity.ColorMultiplier.G, entity.ColorMultiplier.B, entity.ColorMultiplier.A);

    public virtual void CalculateTransformation(SharpRenderer renderer)
    {
        uint modelId = ResolveRenderModelId(renderer);
        var modelAdapter = renderer?.Assets?.GetModelAdapter(modelId);
        world = (modelAdapter != null ? modelAdapter.TransformMatrix : Matrix.Identity)
            * Matrix.Scaling(ScaleVector)
            * Matrix.RotationYawPitchRoll(entity.Angle.X, entity.Angle.Y, entity.Angle.Z)
            * Matrix.Translation(PositionVector);

        CreateBoundingBox(renderer);
        ResetMovementPreview();
    }

    protected virtual uint ResolveRenderModelId(SharpRenderer renderer) => ModelAssetId;

    protected virtual void CreateBoundingBox(SharpRenderer renderer)
    {
        var model = renderer?.Assets?.GetModelFromRenderingDictionary(ResolveRenderModelId(renderer));
        boundingBox = RenderGeometryMath.CreateBoundingBox(
            model?.vertexListG ?? renderer?.cubeVertices,
            world,
            model != null ? 1f : 0.5f);
    }

    public virtual bool ShouldDraw(SharpRenderer renderer)
    {
        if (host.IsSelected)
            return true;
        if (renderer?.Visibility?.IsHidden(host) ?? AssetVisibilityState.Default.IsHidden(host))
            return false;
        if (host.IsInvisible)
            return false;
        if (EntityRenderAdapter.MovementPreview)
            return true;

        var sceneState = renderer?.SceneState;
        if (sceneState != null && sceneState.RenderBasedOnLodt && GetDistanceFrom(renderer.Camera.Position) > sceneState.GetMaxDistance(ResolveRenderModelId(renderer)))
            return false;

        return renderer.frustum.Intersects(ref boundingBox);
    }

    public virtual bool TryGetExportableModel(AssetRenderer renderer, out uint modelAssetId, out string assetName, out Matrix exportWorld)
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

    public virtual void Draw(SharpRenderer renderer)
    {
#if DEBUG
        if (host.IsSelected && !renderer.isDrawingSelectionMask)
        {
            renderer.DrawBoundingBox(boundingBox);
            renderer.debugSelectedObjects.Add($"[{host.AssetID:X8}] {host.AssetName}");
        }
#endif
        var modelAdapter = renderer.Assets.GetModelAdapter(ResolveRenderModelId(renderer));
        if (modelAdapter != null)
            modelAdapter.Draw(renderer, LocalWorld(renderer), ColorVector, Vector3.Zero, host.IsSelected);
        else
            renderer.DrawCube(LocalWorld(renderer), host.IsSelected);
    }

    public virtual bool SpecialBlendMode(SharpRenderer renderer)
    {
        var modelAdapter = renderer?.Assets?.GetModelAdapter(ResolveRenderModelId(renderer));
        return modelAdapter == null || modelAdapter.SpecialBlendMode(renderer);
    }

    public virtual float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ShouldDraw(renderer) && ray.Intersects(ref boundingBox))
        {
            var model = renderer?.Assets?.GetModelFromRenderingDictionary(ResolveRenderModelId(renderer));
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
        BoundingBoxMath.DistanceToBoundingBoxOrOrigin(cameraPosition, in boundingBox, PositionVector);

    public virtual float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward)
    {
        Vector3 center = (boundingBox.Minimum + boundingBox.Maximum) * 0.5f;
        return Vector3.Dot(center - cameraPosition, cameraForward);
    }

    public virtual void UpdateMovementPreview(double frames)
    {
        localFrameCounter += frames;
    }

    public virtual void ResetMovementPreview()
    {
        localFrameCounter = -1;
    }

    public virtual Matrix LocalWorld(SharpRenderer renderer = null) => world;
}

public sealed class EvilHopPickupEntityRenderAdapter : EvilHopEntityRenderAdapter
{
    private readonly PickupAsset pickup;

    public EvilHopPickupEntityRenderAdapter(
        AssetHost host,
        PickupAsset pickup,
        AssetRenderer assetRenderer = null,
        IArchiveContext archiveContext = null)
        : base(host, pickup, assetRenderer, archiveContext)
    {
        this.pickup = pickup;
    }

    protected override uint ResolveRenderModelId(SharpRenderer renderer)
    {
        var sceneState = renderer?.SceneState ?? SceneStateService.Default;
        return sceneState.TryGetPickupModel((uint)pickup.PickupHash, out uint modelId) ? modelId : 0;
    }

    public override bool TryGetExportableModel(AssetRenderer renderer, out uint modelAssetId, out string assetName, out Matrix exportWorld)
    {
        modelAssetId = 0;
        assetName = null;
        exportWorld = Matrix.Identity;

        var visibility = renderer?.Visibility ?? AssetVisibilityState.Default;
        if (host.IsInvisible || visibility.IsHidden(host))
            return false;

        var sceneState = renderer?.SceneState ?? SceneStateService.Default;
        if (!sceneState.TryGetPickupModel((uint)pickup.PickupHash, out uint resolvedModelId))
            return false;

        modelAssetId = resolvedModelId;
        assetName = host.AssetName;
        exportWorld = world;
        return true;
    }

    public override Matrix LocalWorld(SharpRenderer renderer = null)
    {
        if (EntityRenderAdapter.MovementPreview)
        {
            return Matrix.RotationY((float)localFrameCounter * MathUtil.Pi / 60f)
                * Matrix.Scaling(ScaleVector)
                * Matrix.RotationYawPitchRoll(entity.Angle.X, entity.Angle.Y, entity.Angle.Z)
                * Matrix.Translation(PositionVector);
        }

        return world;
    }
}

public sealed class EvilHopNpcEntityRenderAdapter : EvilHopEntityRenderAdapter
{
    private readonly NPCAsset npc;
    private Matrix detectionWorld;
    private float detectionFov;
    private bool hasDetectionVolume;

    public EvilHopNpcEntityRenderAdapter(
        AssetHost host,
        NPCAsset npc,
        AssetRenderer assetRenderer = null,
        IArchiveContext archiveContext = null)
        : base(host, npc, assetRenderer, archiveContext)
    {
        this.npc = npc;
    }

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        base.CalculateTransformation(renderer);

        float fov = npc.ActivateFOV;
        float radius = npc.ActivateRadius;
        float height = npc.DetectHeight;
        float offset = npc.DetectHeightOffset;
        Vector3 pos = PositionVector;
        float yaw = npc.Angle.X;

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
        Vector4 color = ColorVector;
        color.W = color.W == 0f ? 1f : color.W;

        var modelAdapter = renderer.Assets.GetModelAdapter(ModelAssetId);
        if (modelAdapter != null)
            modelAdapter.Draw(renderer, LocalWorld(renderer), color, Vector3.Zero, host.IsSelected);
        else
            renderer.DrawCube(LocalWorld(renderer), host.IsSelected);

        if (host.IsSelected && !renderer.isDrawingSelectionMask && hasDetectionVolume)
            renderer.DrawDetectionSector(detectionWorld, detectionFov);
    }
}

public sealed class EvilHopPlayerEntityRenderAdapter : EvilHopEntityRenderAdapter
{
    public EvilHopPlayerEntityRenderAdapter(
        AssetHost host,
        PlayerAsset player,
        AssetRenderer assetRenderer = null,
        IArchiveContext archiveContext = null)
        : base(host, player, assetRenderer, archiveContext)
    {
    }

    protected override void CreateBoundingBox(SharpRenderer renderer)
    {
        var model = renderer?.Assets?.GetModelFromRenderingDictionary(ModelAssetId);
        boundingBox = RenderGeometryMath.CreateBoundingBox(
            model == null ? renderer?.pyramidVertices : model.vertexListG,
            world);
    }

    public override void Draw(SharpRenderer renderer)
    {
        Vector4 color = ColorVector;
        color.W = color.W == 0f ? 1f : color.W;

        var modelAdapter = renderer.Assets.GetModelAdapter(ModelAssetId);
        if (modelAdapter != null)
            modelAdapter.Draw(renderer, LocalWorld(renderer), color, Vector3.Zero, host.IsSelected);
        else
            renderer.DrawPyramid(LocalWorld(renderer), host.IsSelected, 1f);
    }
}

public sealed class EvilHopBoulderEntityRenderAdapter : EvilHopEntityRenderAdapter
{
    public EvilHopBoulderEntityRenderAdapter(
        AssetHost host,
        BoulderAsset boulder,
        AssetRenderer assetRenderer = null,
        IArchiveContext archiveContext = null)
        : base(host, boulder, assetRenderer, archiveContext)
    {
    }

    public override void Draw(SharpRenderer renderer)
    {
        Vector4 color = ColorVector;
        color.W = color.W == 0f ? 1f : color.W;

        var modelAdapter = renderer.Assets.GetModelAdapter(ModelAssetId);
        if (modelAdapter != null)
            modelAdapter.Draw(renderer, LocalWorld(renderer), color, Vector3.Zero, host.IsSelected);
        else
            renderer.DrawCube(LocalWorld(renderer), host.IsSelected);
    }
}

public sealed class EvilHopTriggerEntityRenderAdapter : EvilHopEntityRenderAdapter
{
    private readonly TriggerAsset trigger;
    private BoundingSphere boundingSphere;
    private Matrix pivotWorld;

    public EvilHopTriggerEntityRenderAdapter(
        AssetHost host,
        TriggerAsset trigger,
        AssetRenderer assetRenderer = null,
        IArchiveContext archiveContext = null)
        : base(host, trigger, assetRenderer, archiveContext)
    {
        this.trigger = trigger;
    }

    public override bool IsWidget => true;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        Vector3 min = new(trigger.TriggerPosition0.X, trigger.TriggerPosition0.Y, trigger.TriggerPosition0.Z);
        Vector3 max = new(trigger.TriggerPosition1.X, trigger.TriggerPosition1.Y, trigger.TriggerPosition1.Z);
        Vector3 pos = PositionVector;

        if (trigger.Kind == TriggerAsset.Shape.Box)
        {
            Vector3 boxSize = max - min;
            Vector3 midPos = (min + max) / 2f;

            world = Matrix.Scaling(boxSize)
                * Matrix.Translation(midPos)
                * Matrix.Translation(-pos)
                * Matrix.RotationYawPitchRoll(trigger.Angle.X, trigger.Angle.Y, trigger.Angle.Z)
                * Matrix.Translation(pos);
        }
        else if (trigger.Kind is TriggerAsset.Shape.Sphere or TriggerAsset.Shape.VSphere)
        {
            float radius = max.X;
            world = Matrix.Scaling(radius * 2f)
                * Matrix.Translation(min)
                * Matrix.Translation(-pos)
                * Matrix.RotationYawPitchRoll(trigger.Angle.X, trigger.Angle.Y, trigger.Angle.Z)
                * Matrix.Translation(pos);
        }
        else
        {
            float radius = max.X;
            float height = max.Y;
            world = Matrix.Scaling(radius * 2f, height * 2f, radius * 2f)
                * Matrix.Translation(min)
                * Matrix.Translation(-pos)
                * Matrix.RotationYawPitchRoll(trigger.Angle.X, trigger.Angle.Y, trigger.Angle.Z)
                * Matrix.Translation(pos);
        }

        pivotWorld = Matrix.Translation(pos);
        CreateBoundingBox(renderer);
    }

    protected override void CreateBoundingBox(SharpRenderer renderer)
    {
        if (trigger.Kind is TriggerAsset.Shape.Sphere or TriggerAsset.Shape.VSphere)
        {
            boundingSphere = new BoundingSphere(
                new Vector3(trigger.TriggerPosition0.X, trigger.TriggerPosition0.Y, trigger.TriggerPosition0.Z),
                trigger.TriggerPosition1.X);
            boundingBox = BoundingBox.FromSphere(boundingSphere);
        }
        else
        {
            boundingBox = RenderGeometryMath.CreateBoundingBox(
                trigger.Kind == TriggerAsset.Shape.Box ? renderer?.cubeVertices : renderer?.cylinderVertices,
                world);
        }
    }

    public override void Draw(SharpRenderer renderer)
    {
        if (trigger.Kind == TriggerAsset.Shape.Box)
            renderer.DrawCube(world, host.IsSelected, 1f);
        else if (trigger.Kind is TriggerAsset.Shape.Sphere or TriggerAsset.Shape.VSphere)
            renderer.DrawSphere(boundingSphere, host.IsSelected, renderer.trigColor);
        else
            renderer.DrawCylinder(world, host.IsSelected, renderer.trigColor);

        if (host.IsSelected)
            renderer.DrawCube(pivotWorld, host.IsSelected);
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

        if (trigger.Kind == TriggerAsset.Shape.Box)
        {
            if (ray.Intersects(ref boundingBox))
                return RenderGeometryMath.TriangleIntersection(ray, renderer?.cubeTriangles, renderer?.cubeVertices, world);
        }
        else if (trigger.Kind is TriggerAsset.Shape.Sphere or TriggerAsset.Shape.VSphere)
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
        if (trigger.Kind is TriggerAsset.Shape.Sphere or TriggerAsset.Shape.VSphere)
            return Vector3.Distance(cameraPosition, boundingSphere.Center) - boundingSphere.Radius;

        return base.GetDistanceFrom(cameraPosition);
    }
}

public sealed class EvilHopUiEntityRenderAdapter : EvilHopEntityRenderAdapter
{
    private readonly UIAsset ui;
    private readonly UIFontAsset uiFont;

    public EvilHopUiEntityRenderAdapter(
        AssetHost host,
        UIAsset ui,
        AssetRenderer assetRenderer = null,
        IArchiveContext archiveContext = null)
        : base(host, ui, assetRenderer, archiveContext)
    {
        this.ui = ui;
    }

    public EvilHopUiEntityRenderAdapter(
        AssetHost host,
        UIFontAsset uiFont,
        AssetRenderer assetRenderer = null,
        IArchiveContext archiveContext = null)
        : base(host, uiFont, assetRenderer, archiveContext)
    {
        this.uiFont = uiFont;
    }

    public override bool IsUI => true;
    public override float UiSortZ => entity.Position.Z;
    public override bool IsUIAsset => true;

    private ushort Width => uiFont != null ? uiFont.Width : ui.Width;
    private ushort Height => uiFont != null ? uiFont.Height : ui.Height;
    private uint TextureId => uiFont != null ? uiFont.TextureId.Value : ui.TextureId.Value;
    private bool IsModelUi => uiFont == null && TextureId == 0;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        var modelAdapter = renderer?.Assets?.GetModelAdapter(ModelAssetId);
        world = modelAdapter != null ? modelAdapter.TransformMatrix : Matrix.Identity;

        if (IsModelUi)
        {
            world *= Matrix.Scaling(ScaleVector)
                * Matrix.Scaling(Width, Height, 1f)
                * Matrix.RotationYawPitchRoll(entity.Angle.X, entity.Angle.Y, entity.Angle.Z)
                * Matrix.Translation(entity.Position.X, -entity.Position.Y, -entity.Position.Z);
        }
        else
        {
            world *= Matrix.Scaling(Width, Height, 1f)
                * Matrix.Translation(entity.Position.X, -entity.Position.Y, -entity.Position.Z);
        }

        CreateBoundingBox(renderer);
    }

    protected override void CreateBoundingBox(SharpRenderer renderer)
    {
        if (IsModelUi)
        {
            base.CreateBoundingBox(renderer);
        }
        else
        {
            var model = renderer?.Assets?.GetModelFromRenderingDictionary(ModelAssetId);
            boundingBox = RenderGeometryMath.CreateBoundingBox(model?.vertexListG ?? renderer?.planeVertices, world);
        }
    }

    public override void Draw(SharpRenderer renderer)
    {
        if (IsModelUi)
            base.Draw(renderer);
        else
            renderer.DrawPlane(world, host.IsSelected, TextureId, Vector3.Zero);
    }

    public override bool ShouldDraw(SharpRenderer renderer)
    {
        if (host.IsSelected)
            return true;
        if (renderer?.Visibility?.IsHidden(host) ?? AssetVisibilityState.Default.IsHidden(host))
            return false;
        if (host.IsInvisible)
            return false;
        if (renderer.isDrawingUI)
            return true;

        return renderer.frustum.Intersects(ref boundingBox);
    }

    public override bool SpecialBlendMode(SharpRenderer renderer) => true;

    public override float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (IsModelUi)
            return base.GetIntersectionPosition(renderer, ray);

        if (ShouldDraw(renderer) && ray.Intersects(ref boundingBox))
            return RenderGeometryMath.TriangleIntersection(ray, renderer?.planeTriangles, renderer?.planeVertices, world);
        return null;
    }
}
