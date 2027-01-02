using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System.Collections.Generic;

namespace IndustrialPark.Rendering;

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

    internal override void CollectReferencedModelIds(AssetRenderer renderer, List<uint> modelIds) { }

    private TriggerShape ResolveTriggerShape() =>
        trigger.Kind switch
        {
            TriggerAsset.Shape.Box => TriggerShape.Box,
            TriggerAsset.Shape.Sphere or TriggerAsset.Shape.VSphere => TriggerShape.Sphere,
            _ => TriggerShape.Cylinder
        };

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        Vector3 min = new(trigger.TriggerPosition0.X, trigger.TriggerPosition0.Y, trigger.TriggerPosition0.Z);
        Vector3 max = new(trigger.TriggerPosition1.X, trigger.TriggerPosition1.Y, trigger.TriggerPosition1.Z);
        Vector3 pos = PositionVector;

        world = EntityRenderAdapterHelpers.ComputeTriggerWorld(
            ResolveTriggerShape(),
            min,
            max,
            max.X,
            max.Y,
            pos,
            trigger.Angle.X,
            trigger.Angle.Y,
            trigger.Angle.Z);

        pivotWorld = Matrix.Translation(pos);
        CreateBoundingBox(renderer);
    }

    protected override void CreateBoundingBox(SharpRenderer renderer)
    {
        if (trigger.Kind is TriggerAsset.Shape.Sphere or TriggerAsset.Shape.VSphere)
        {
            boundingSphere = EntityRenderAdapterHelpers.ComputeTriggerSphereBounds(in world, trigger.TriggerPosition1.X, out boundingBox);
        }
        else
        {
            boundingBox = RenderGeometryMath.CreateBoundingBox(
                trigger.Kind == TriggerAsset.Shape.Box ? renderer?.cubeVertices : renderer?.cylinderVertices,
                world);
        }
    }

    public override bool ShouldDraw(SharpRenderer renderer) =>
        trigger.Kind is TriggerAsset.Shape.Sphere or TriggerAsset.Shape.VSphere
            ? ShouldDrawSphereWidget(renderer, host.IsSelected, host.IsInvisible, IsAssetHidden(renderer, host), ref boundingSphere)
            : ShouldDrawWidget(renderer, host.IsSelected, host.IsInvisible, IsAssetHidden(renderer, host), ref boundingBox);

    internal static bool ShouldDrawPivotCube(bool isSelected, bool isDrawingSelectionMask) =>
        isSelected && !isDrawingSelectionMask;

    public override void Draw(SharpRenderer renderer)
    {
        if (trigger.Kind == TriggerAsset.Shape.Box)
            renderer.DrawCube(world, host.IsSelected, 1f);
        else if (trigger.Kind is TriggerAsset.Shape.Sphere or TriggerAsset.Shape.VSphere)
            renderer.DrawSphere(boundingSphere, host.IsSelected, renderer.trigColor);
        else
            renderer.DrawCylinder(world, host.IsSelected, renderer.trigColor);

        if (ShouldDrawPivotCube(host.IsSelected, renderer.isDrawingSelectionMask))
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

    internal override float? GetIntersectionPositionAfterBoxCheck(SharpRenderer renderer, Ray ray)
    {
        if (!ShouldDraw(renderer))
            return null;

        if (trigger.Kind == TriggerAsset.Shape.Box)
            return RenderGeometryMath.TriangleIntersection(ray, renderer?.cubeTriangles, renderer?.cubeVertices, world);

        if (trigger.Kind is TriggerAsset.Shape.Sphere or TriggerAsset.Shape.VSphere)
        {
            if (ray.Intersects(ref boundingSphere))
                return RenderGeometryMath.TriangleIntersection(ray, renderer?.sphereTriangles, renderer?.sphereVertices, world);
            return null;
        }

        return RenderGeometryMath.TriangleIntersection(ray, renderer?.cylinderTriangles, renderer?.cylinderVertices, world);
    }

    public override float GetDistanceFrom(Vector3 cameraPosition)
    {
        if (trigger.Kind is TriggerAsset.Shape.Sphere or TriggerAsset.Shape.VSphere)
            return Vector3.Distance(cameraPosition, boundingSphere.Center) - boundingSphere.Radius;

        return base.GetDistanceFrom(cameraPosition);
    }
}
