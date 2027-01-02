using EvilHop.Assets;
using IndustrialPark.Archives;
using SharpDX;
using System;

namespace IndustrialPark.Rendering;

public sealed class EvilHopPointerDynaRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter
{
    private readonly AssetHost host;
    private readonly PointerDynamicAsset pointer;

    public EvilHopPointerDynaRenderAdapter(AssetHost host, PointerDynamicAsset pointer)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.pointer = pointer ?? throw new ArgumentNullException(nameof(pointer));
    }

    public override uint AssetID => host.AssetID;
    public override object TargetAsset => host;
    public override bool IsSelected => host.IsSelected;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        world = Matrix.RotationYawPitchRoll(
                MathUtil.DegreesToRadians(pointer.Yaw),
                MathUtil.DegreesToRadians(pointer.Pitch),
                MathUtil.DegreesToRadians(pointer.Roll))
            * Matrix.Translation(pointer.Position.X, pointer.Position.Y, pointer.Position.Z);
        boundingBox = RenderGeometryMath.CreateBoundingBox(renderer?.pyramidVertices, world);
    }

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawWidget(
            renderer,
            host.IsSelected,
            host.IsInvisible,
            IsAssetHidden(renderer, host),
            ref boundingBox);

    public override void Draw(SharpRenderer renderer) => renderer.DrawPyramid(world, host.IsSelected, 1f);
    public override bool SpecialBlendMode(SharpRenderer renderer) => true;

    public override float GetDistanceFrom(Vector3 position) =>
        Vector3.Distance(position, new Vector3(pointer.Position.X, pointer.Position.Y, pointer.Position.Z));

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ShouldDraw(renderer) && ray.Intersects(ref boundingBox))
            return RenderGeometryMath.TriangleIntersection(ray, renderer?.pyramidTriangles, renderer?.pyramidVertices, world);
        return null;
    }
}

public sealed class EvilHopPyramidDynaRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter
{
    private readonly AssetHost host;
    private readonly Func<Vector3> getPosition;
    private readonly Func<(float Yaw, float Pitch, float Roll)> getRotation;
    private readonly float widgetScale;
    private readonly Matrix preRotation;
    private readonly bool rotationInDegrees;

    public EvilHopPyramidDynaRenderAdapter(
        AssetHost host,
        Func<Vector3> getPosition,
        Func<(float Yaw, float Pitch, float Roll)> getRotation,
        float widgetScale = 0.5f,
        Matrix? preRotation = null,
        bool rotationInDegrees = false)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.getPosition = getPosition ?? throw new ArgumentNullException(nameof(getPosition));
        this.getRotation = getRotation ?? throw new ArgumentNullException(nameof(getRotation));
        this.widgetScale = widgetScale;
        this.preRotation = preRotation ?? Matrix.Identity;
        this.rotationInDegrees = rotationInDegrees;
    }

    public override uint AssetID => host.AssetID;
    public override object TargetAsset => host;
    public override bool IsSelected => host.IsSelected;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        var (yaw, pitch, roll) = getRotation();
        if (rotationInDegrees)
        {
            yaw = MathUtil.DegreesToRadians(yaw);
            pitch = MathUtil.DegreesToRadians(pitch);
            roll = MathUtil.DegreesToRadians(roll);
        }

        world = preRotation
            * Matrix.RotationYawPitchRoll(yaw, pitch, roll)
            * Matrix.Translation(getPosition());
        boundingBox = RenderGeometryMath.CreateBoundingBox(renderer?.pyramidVertices, world, widgetScale);
    }

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawWidget(
            renderer,
            host.IsSelected,
            host.IsInvisible,
            IsAssetHidden(renderer, host),
            ref boundingBox);

    public override void Draw(SharpRenderer renderer) =>
        renderer.DrawPyramid(world, host.IsSelected, widgetScale);

    public override bool SpecialBlendMode(SharpRenderer renderer) => true;

    public override float GetDistanceFrom(Vector3 position) =>
        Vector3.Distance(position, getPosition());

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ShouldDraw(renderer) && ray.Intersects(ref boundingBox))
            return RenderGeometryMath.TriangleIntersection(
                ray,
                renderer?.pyramidTriangles,
                renderer?.pyramidVertices,
                Matrix.Scaling(widgetScale) * world);
        return null;
    }
}

public sealed class EvilHopSphereDynaRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter
{
    private readonly AssetHost host;
    private readonly Func<Vector3> getPosition;
    private readonly Func<float> getRadius;
    private readonly bool useBoundingSphere;
    private BoundingSphere boundingSphere;

    public EvilHopSphereDynaRenderAdapter(
        AssetHost host,
        Func<Vector3> getPosition,
        Func<float> getRadius,
        bool useBoundingSphere = true)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.getPosition = getPosition ?? throw new ArgumentNullException(nameof(getPosition));
        this.getRadius = getRadius ?? throw new ArgumentNullException(nameof(getRadius));
        this.useBoundingSphere = useBoundingSphere;
    }

    public override uint AssetID => host.AssetID;
    public override object TargetAsset => host;
    public override bool IsSelected => host.IsSelected;
    public override bool IsWidget => true;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        Vector3 position = getPosition();
        float radius = getRadius();
        world = Matrix.Scaling(radius * 2f) * Matrix.Translation(position);
        boundingSphere = new BoundingSphere(position, radius);
        boundingBox = useBoundingSphere
            ? BoundingBox.FromSphere(boundingSphere)
            : RenderGeometryMath.CreateBoundingBox(renderer?.sphereVertices, world);
    }

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawWidget(
            renderer,
            host.IsSelected,
            host.IsInvisible,
            IsAssetHidden(renderer, host),
            ref boundingBox);

    public override void Draw(SharpRenderer renderer)
    {
        if (useBoundingSphere)
            renderer.DrawSphere(boundingSphere, host.IsSelected, renderer.trigColor);
        else
            renderer.DrawSphere(world, host.IsSelected, renderer.trigColor);
    }

    public override bool SpecialBlendMode(SharpRenderer renderer) => true;

    public override float GetDistanceFrom(Vector3 position) =>
        Vector3.Distance(position, getPosition());

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ShouldDraw(renderer) && ray.Intersects(ref boundingBox))
            return RenderGeometryMath.TriangleIntersection(
                ray,
                renderer?.sphereTriangles,
                renderer?.sphereVertices,
                world);
        return null;
    }
}

public sealed class EvilHopLightningDynaRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter
{
    private readonly AssetHost host;
    private readonly EffectLightningDynamicAsset lightning;
    private Matrix world2 = Matrix.Identity;

    public EvilHopLightningDynaRenderAdapter(AssetHost host, EffectLightningDynamicAsset lightning)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.lightning = lightning ?? throw new ArgumentNullException(nameof(lightning));
    }

    public override uint AssetID => host.AssetID;
    public override object TargetAsset => host;
    public override bool IsSelected => host.IsSelected;

    internal Matrix EndWorldMatrix => world2;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        var start = lightning.Physical.StartPosition;
        var end = lightning.Physical.EndPosition;
        world = Matrix.Translation(start.X, start.Y, start.Z);
        world2 = Matrix.Translation(end.X, end.Y, end.Z);

        bool hasStartCube = lightning.FollowStartId.Value == 0;
        bool hasEndCube = lightning.FollowEndId.Value == 0;

        if (hasStartCube && hasEndCube)
        {
            BoundingBox startBox = RenderGeometryMath.CreateBoundingBox(renderer?.cubeVertices, world, 0.5f);
            BoundingBox endBox = RenderGeometryMath.CreateBoundingBox(renderer?.cubeVertices, world2, 0.5f);
            boundingBox = BoundingBox.Merge(startBox, endBox);
        }
        else if (hasStartCube)
        {
            boundingBox = RenderGeometryMath.CreateBoundingBox(renderer?.cubeVertices, world, 0.5f);
        }
        else if (hasEndCube)
        {
            boundingBox = RenderGeometryMath.CreateBoundingBox(renderer?.cubeVertices, world2, 0.5f);
        }
        else
        {
            boundingBox = new BoundingBox();
        }
    }

    public override bool ShouldDraw(SharpRenderer renderer) =>
        (lightning.FollowStartId.Value == 0 || (host.IsSelected && lightning.FollowEndId.Value == 0)) &&
        ShouldDrawWidget(
            renderer,
            host.IsSelected,
            host.IsInvisible,
            IsAssetHidden(renderer, host),
            ref boundingBox);

    public override void Draw(SharpRenderer renderer)
    {
        if (lightning.FollowStartId.Value == 0)
            renderer.DrawCube(world, host.IsSelected);
        if (host.IsSelected && lightning.FollowEndId.Value == 0)
            renderer.DrawCube(world2, true);
    }

    public override bool SpecialBlendMode(SharpRenderer renderer) => true;

    public override float GetDistanceFrom(Vector3 position)
    {
        var start = lightning.Physical.StartPosition;
        return Vector3.Distance(position, new Vector3(start.X, start.Y, start.Z));
    }

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (!ShouldDraw(renderer) || !ray.Intersects(ref boundingBox))
            return null;

        float? closestHit = null;

        if (lightning.FollowStartId.Value == 0)
        {
            closestHit = RenderGeometryMath.TriangleIntersection(
                ray,
                renderer?.cubeTriangles,
                renderer?.cubeVertices,
                Matrix.Scaling(0.5f) * world);
        }

        if (host.IsSelected && lightning.FollowEndId.Value == 0)
        {
            float? endHit = RenderGeometryMath.TriangleIntersection(
                ray,
                renderer?.cubeTriangles,
                renderer?.cubeVertices,
                Matrix.Scaling(0.5f) * world2);

            if (endHit.HasValue && (!closestHit.HasValue || endHit.Value < closestHit.Value))
                closestHit = endHit;
        }

        return closestHit;
    }
}

public sealed class EvilHopCubeDynaRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter
{
    private readonly AssetHost host;
    private readonly Func<Vector3> getPosition;
    private readonly Func<(float Yaw, float Pitch, float Roll)> getRotation;
    private readonly float widgetScale;
    private readonly bool rotationInDegrees;

    public EvilHopCubeDynaRenderAdapter(
        AssetHost host,
        Func<Vector3> getPosition,
        Func<(float Yaw, float Pitch, float Roll)> getRotation = null,
        float widgetScale = 0.5f,
        bool rotationInDegrees = false)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.getPosition = getPosition ?? throw new ArgumentNullException(nameof(getPosition));
        this.getRotation = getRotation;
        this.widgetScale = widgetScale;
        this.rotationInDegrees = rotationInDegrees;
    }

    public override uint AssetID => host.AssetID;
    public override object TargetAsset => host;
    public override bool IsSelected => host.IsSelected;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        Vector3 position = getPosition();
        if (getRotation != null)
        {
            var (yaw, pitch, roll) = getRotation();
            if (rotationInDegrees)
            {
                yaw = MathUtil.DegreesToRadians(yaw);
                pitch = MathUtil.DegreesToRadians(pitch);
                roll = MathUtil.DegreesToRadians(roll);
            }

            world = Matrix.RotationYawPitchRoll(yaw, pitch, roll) * Matrix.Translation(position);
        }
        else
        {
            world = Matrix.Translation(position);
        }

        boundingBox = RenderGeometryMath.CreateBoundingBox(renderer?.cubeVertices, world, widgetScale);
    }

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawWidget(
            renderer,
            host.IsSelected,
            host.IsInvisible,
            IsAssetHidden(renderer, host),
            ref boundingBox);

    public override void Draw(SharpRenderer renderer) =>
        renderer.DrawCube(world, host.IsSelected, widgetScale);

    public override bool SpecialBlendMode(SharpRenderer renderer) => true;

    public override float GetDistanceFrom(Vector3 position) =>
        Vector3.Distance(position, getPosition());

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ShouldDraw(renderer) && ray.Intersects(ref boundingBox))
            return RenderGeometryMath.TriangleIntersection(
                ray,
                renderer?.cubeTriangles,
                renderer?.cubeVertices,
                Matrix.Scaling(widgetScale) * world);
        return null;
    }
}
