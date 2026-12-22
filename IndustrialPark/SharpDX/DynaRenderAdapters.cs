using IndustrialPark.Assets;
using RenderWareFile;
using SharpDX;
using System;
using System.Collections.Generic;

namespace IndustrialPark;

public sealed class DynaEnemyRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter
{
    private readonly DynaEnemy enemy;

    public DynaEnemyRenderAdapter(DynaEnemy enemy)
    {
        this.enemy = enemy ?? throw new ArgumentNullException(nameof(enemy));
    }

    public DynaEnemy EnemyAsset => enemy;
    public override uint AssetID => enemy.assetID;
    public override object TargetAsset => enemy;
    public override bool IsSelected => enemy.isSelected;

    internal override void CollectReferencedModelIds(AssetRenderer renderer, List<uint> modelIds) =>
        AddReferencedModelId(modelIds, enemy.Model);

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        world = EntityRenderAdapterHelpers.ComputeEntityWorld(
            renderer,
            enemy.Model,
            new Vector3(enemy.ScaleX, enemy.ScaleY, enemy.ScaleZ),
            MathUtil.DegreesToRadians(enemy.Yaw),
            MathUtil.DegreesToRadians(enemy.Pitch),
            MathUtil.DegreesToRadians(enemy.Roll),
            new Vector3(enemy.PositionX, enemy.PositionY, enemy.PositionZ));

        boundingBox = EntityRenderAdapterHelpers.CreateEntityBoundingBox(renderer, enemy.Model, world);
    }

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawEntity(
            renderer,
            enemy.isSelected,
            enemy.isInvisible,
            renderer?.Visibility?.IsHidden(enemy.Type) ?? false,
            movementPreview: false,
            enemy.Model,
            ref boundingBox);

    public override void Draw(SharpRenderer renderer)
    {
        Vector4 color = new Vector4(enemy.ColorRed, enemy.ColorGreen, enemy.ColorBlue, enemy.ColorAlpha);
        EntityRenderAdapterHelpers.DrawModelOrCube(
            renderer,
            ResolveModelAdapter(renderer, enemy.Model),
            world,
            color,
            Vector3.Zero,
            enemy.isSelected);
    }

    public override bool SpecialBlendMode(SharpRenderer renderer) =>
        EntityRenderAdapterHelpers.HasSpecialBlendMode(renderer, ResolveModelAdapter(renderer, enemy.Model));

    internal override ulong GetDrawPasses(SharpRenderer renderer) => GetModelDrawPasses(renderer, enemy.Model);

    public override float GetDistanceFrom(Vector3 cameraPosition) =>
        Vector3.Distance(cameraPosition, new Vector3(enemy.PositionX, enemy.PositionY, enemy.PositionZ));

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray) =>
        EntityRenderAdapterHelpers.RaycastModelOrCube(
            renderer,
            ray,
            enemy.Model,
            world,
            ref boundingBox,
            ShouldDraw(renderer));

    public override bool TryGetExportableModel(AssetRenderer renderer, out uint modelAssetId, out string assetName, out Matrix exportWorld)
    {
        if (enemy.isInvisible || (renderer?.Visibility?.IsHidden(enemy.Type) ?? false))
        {
            modelAssetId = 0;
            assetName = null;
            exportWorld = Matrix.Identity;
            return false;
        }

        modelAssetId = enemy.Model;
        assetName = enemy.assetName;
        exportWorld = world;
        return true;
    }
}

public class RenderableDynaRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter
{
    protected readonly RenderableDynaBase dyna;
    protected readonly IArchiveContext archiveContext;

    public RenderableDynaRenderAdapter(RenderableDynaBase dyna, IArchiveContext archiveContext = null)
    {
        this.dyna = dyna ?? throw new ArgumentNullException(nameof(dyna));
        this.archiveContext = archiveContext;
    }

    public static RenderableDynaRenderAdapter Create(RenderableDynaBase dyna, IArchiveContext archiveContext = null) =>
        dyna switch
        {
            RenderableRotatableDynaBase rotatable => new DynaRotatableCubeRenderAdapter(rotatable, archiveContext),
            _ => new RenderableDynaRenderAdapter(dyna, archiveContext),
        };

    public override uint AssetID => dyna.assetID;
    public override object TargetAsset => dyna;
    public override bool IsSelected => dyna.isSelected;

    protected virtual float WidgetScale => 0.5f;
    protected internal virtual List<Vector3> GetVertexSource(SharpRenderer renderer) => renderer?.cubeVertices;
    protected internal virtual List<Triangle> GetTriangleSource(SharpRenderer renderer) => renderer?.cubeTriangles;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        world = Matrix.Translation(dyna.PositionX, dyna.PositionY, dyna.PositionZ);
        boundingBox = RenderGeometryMath.CreateBoundingBox(GetVertexSource(renderer), world, WidgetScale);
    }

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawWidget(
            renderer,
            dyna.isSelected,
            dyna.isInvisible,
            renderer?.Visibility?.IsHidden(dyna.Type) ?? false,
            ref boundingBox);

    public override void Draw(SharpRenderer renderer) => renderer.DrawCube(world, dyna.isSelected);
    public override bool SpecialBlendMode(SharpRenderer renderer) => true;

    public override float GetDistanceFrom(Vector3 cameraPosition) =>
        Vector3.Distance(cameraPosition, new Vector3(dyna.PositionX, dyna.PositionY, dyna.PositionZ));

    public virtual float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ShouldDraw(renderer) && ray.Intersects(ref boundingBox))
            return RenderGeometryMath.TriangleIntersection(ray, GetTriangleSource(renderer), GetVertexSource(renderer), Matrix.Scaling(WidgetScale) * world);
        return null;
    }
}

public class DynaRotatableCubeRenderAdapter : RenderableDynaRenderAdapter
{
    protected readonly RenderableRotatableDynaBase rotatable;

    public DynaRotatableCubeRenderAdapter(RenderableRotatableDynaBase rotatable, IArchiveContext archiveContext = null)
        : base(rotatable, archiveContext)
    {
        this.rotatable = rotatable;
    }

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        world = Matrix.RotationYawPitchRoll(
                MathUtil.DegreesToRadians(rotatable.Yaw),
                MathUtil.DegreesToRadians(rotatable.Pitch),
                MathUtil.DegreesToRadians(rotatable.Roll))
            * Matrix.Translation(rotatable.PositionX, rotatable.PositionY, rotatable.PositionZ);

        boundingBox = RenderGeometryMath.CreateBoundingBox(GetVertexSource(renderer), world, WidgetScale);
    }
}
