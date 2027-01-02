using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;

namespace IndustrialPark.Rendering;

public sealed class EvilHopMvptRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter
{
    private readonly AssetHost host;
    private readonly MovePointAsset mvpt;
    private readonly SceneStateService sceneState;
    private BoundingSphere boundingSphere;

    public EvilHopMvptRenderAdapter(AssetHost host, MovePointAsset mvpt, SceneStateService sceneState = null)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.mvpt = mvpt ?? throw new ArgumentNullException(nameof(mvpt));
        this.sceneState = sceneState;
    }

    private bool DrawAsPoint => (sceneState ?? SceneStateService.Default).DrawMovePointsAsPoints || mvpt.ArenaRadius <= 0f;

    private bool ShouldDrawAsPoint(SharpRenderer renderer) =>
        (sceneState ?? renderer?.SceneState ?? SceneStateService.Default).DrawMovePointsAsPoints || mvpt.ArenaRadius <= 0f;

    public override uint AssetID => host.AssetID;
    public override object TargetAsset => host;
    public override bool IsSelected => host.IsSelected;
    public override bool IsWidget => !DrawAsPoint;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        var position = new Vector3(mvpt.Position.X, mvpt.Position.Y, mvpt.Position.Z);
        if (ShouldDrawAsPoint(renderer))
        {
            world = Matrix.RotationX(MathUtil.PiOverTwo) * Matrix.Translation(position + new Vector3(0f, 0.5f, 0f));
            boundingBox = RenderGeometryMath.CreateBoundingBox(renderer?.pyramidVertices, world);
            boundingSphere = BoundingSphere.FromBox(boundingBox);
        }
        else
        {
            world = Matrix.Scaling(mvpt.ArenaRadius * 2f) * Matrix.Translation(position);
            boundingSphere = new BoundingSphere(position, mvpt.ArenaRadius);
            boundingBox = BoundingBox.FromSphere(boundingSphere);
        }
    }

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawWidget(renderer, host.IsSelected, host.IsInvisible, IsAssetHidden(renderer, host), ref boundingBox);

    public override void Draw(SharpRenderer renderer)
    {
        if (ShouldDrawAsPoint(renderer))
            renderer.DrawPyramid(world, host.IsSelected, 1f, renderer.mvptColor);
        else
            renderer.DrawSphere(boundingSphere, host.IsSelected, renderer.mvptColor);
    }

    public override bool SpecialBlendMode(SharpRenderer renderer) => true;
    public override float GetDistanceFrom(Vector3 position) =>
        Vector3.Distance(position, new Vector3(mvpt.Position.X, mvpt.Position.Y, mvpt.Position.Z)) - Math.Max(0f, mvpt.ArenaRadius);

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ShouldDraw(renderer) && ray.Intersects(ref boundingSphere))
        {
            return ShouldDrawAsPoint(renderer)
                ? RenderGeometryMath.TriangleIntersection(ray, renderer?.pyramidTriangles, renderer?.pyramidVertices, world)
                : RenderGeometryMath.TriangleIntersection(ray, renderer?.sphereTriangles, renderer?.sphereVertices, world);
        }
        return null;
    }
}

public sealed class EvilHopMrkrRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter
{
    private readonly AssetHost host;
    private readonly MarkerAsset mrkr;

    public EvilHopMrkrRenderAdapter(AssetHost host, MarkerAsset mrkr)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.mrkr = mrkr ?? throw new ArgumentNullException(nameof(mrkr));
    }

    public override uint AssetID => host.AssetID;
    public override object TargetAsset => host;
    public override bool IsSelected => host.IsSelected;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        var position = new Vector3(mrkr.Position.X, mrkr.Position.Y, mrkr.Position.Z);
        world = Matrix.RotationX(MathUtil.PiOverTwo) * Matrix.Translation(position + new Vector3(0f, 0.5f, 0f));
        boundingBox = RenderGeometryMath.CreateBoundingBox(renderer?.pyramidVertices, world);
    }

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawWidget(renderer, host.IsSelected, host.IsInvisible, IsAssetHidden(renderer, host), ref boundingBox);

    public override void Draw(SharpRenderer renderer) => renderer.DrawPyramid(world, host.IsSelected, 1f);
    public override bool SpecialBlendMode(SharpRenderer renderer) => true;
    public override float GetDistanceFrom(Vector3 position) =>
        Vector3.Distance(position, new Vector3(mrkr.Position.X, mrkr.Position.Y, mrkr.Position.Z));

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ShouldDraw(renderer) && ray.Intersects(ref boundingBox))
            return RenderGeometryMath.TriangleIntersection(ray, renderer?.pyramidTriangles, renderer?.pyramidVertices, world);
        return null;
    }
}

public sealed class EvilHopZlinRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter
{
    private readonly AssetHost host;
    private readonly ZipLineAsset zlin;

    public EvilHopZlinRenderAdapter(AssetHost host, ZipLineAsset zlin)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.zlin = zlin ?? throw new ArgumentNullException(nameof(zlin));
    }

    public override uint AssetID => host.AssetID;
    public override object TargetAsset => host;
    public override bool IsSelected => host.IsSelected;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        world = Matrix.Translation(new Vector3(zlin.Position.X, zlin.Position.Y, zlin.Position.Z));
        boundingBox = RenderGeometryMath.CreateBoundingBox(renderer?.cubeVertices, world, 0.5f);
    }

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawWidget(renderer, host.IsSelected, host.IsInvisible, IsAssetHidden(renderer, host), ref boundingBox);

    public override void Draw(SharpRenderer renderer) => renderer.DrawCube(world, host.IsSelected);
    public override bool SpecialBlendMode(SharpRenderer renderer) => true;
    public override float GetDistanceFrom(Vector3 position) =>
        Vector3.Distance(position, new Vector3(zlin.Position.X, zlin.Position.Y, zlin.Position.Z));

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ShouldDraw(renderer) && ray.Intersects(ref boundingBox))
            return RenderGeometryMath.TriangleIntersection(ray, renderer?.cubeTriangles, renderer?.cubeVertices, Matrix.Scaling(0.5f) * world);
        return null;
    }
}

public sealed class EvilHopLiteRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter
{
    private readonly AssetHost host;
    private readonly LightAsset lite;

    public EvilHopLiteRenderAdapter(AssetHost host, LightAsset lite)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.lite = lite ?? throw new ArgumentNullException(nameof(lite));
    }

    public override uint AssetID => host.AssetID;
    public override object TargetAsset => host;
    public override bool IsSelected => host.IsSelected;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        world = Matrix.Translation(new Vector3(lite.Position.X, lite.Position.Y, lite.Position.Z));
        boundingBox = RenderGeometryMath.CreateBoundingBox(renderer?.cubeVertices, world, 0.5f);
    }

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawWidget(renderer, host.IsSelected, host.IsInvisible, IsAssetHidden(renderer, host), ref boundingBox);

    public override void Draw(SharpRenderer renderer) => renderer.DrawCube(world, host.IsSelected);
    public override bool SpecialBlendMode(SharpRenderer renderer) => true;
    public override float GetDistanceFrom(Vector3 position) =>
        Vector3.Distance(position, new Vector3(lite.Position.X, lite.Position.Y, lite.Position.Z));

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ShouldDraw(renderer) && ray.Intersects(ref boundingBox))
            return RenderGeometryMath.TriangleIntersection(ray, renderer?.cubeTriangles, renderer?.cubeVertices, Matrix.Scaling(0.5f) * world);
        return null;
    }
}
