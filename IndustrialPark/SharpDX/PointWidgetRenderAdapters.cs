using IndustrialPark.Assets;
using SharpDX;
using System;

namespace IndustrialPark;

public sealed class MvptRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter
{
    private readonly AssetMVPT mvpt;
    private BoundingSphere boundingSphere;

    public MvptRenderAdapter(AssetMVPT mvpt)
    {
        this.mvpt = mvpt ?? throw new ArgumentNullException(nameof(mvpt));
    }

    public override uint AssetID => mvpt.assetID;
    public override object TargetAsset => mvpt;
    public override bool IsSelected => mvpt.isSelected;
    public override bool IsWidget => !mvpt.DrawAsPoint;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        Vector3 position = new Vector3(mvpt.PositionX, mvpt.PositionY, mvpt.PositionZ);
        if (mvpt.DrawAsPoint)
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
        ShouldDrawWidget(renderer, mvpt.isSelected, mvpt.isInvisible, IsAssetHidden(renderer, AssetType.MovePoint), GetDistanceFrom, ref boundingBox);

    public override void Draw(SharpRenderer renderer)
    {
        if (mvpt.DrawAsPoint)
            renderer.DrawPyramid(world, mvpt.isSelected, 1f, renderer.mvptColor);
        else
            renderer.DrawSphere(boundingSphere, mvpt.isSelected, renderer.mvptColor);
    }

    public override bool SpecialBlendMode(SharpRenderer renderer) => true;
    public override float GetDistanceFrom(Vector3 position) =>
        Vector3.Distance(position, new Vector3(mvpt.PositionX, mvpt.PositionY, mvpt.PositionZ)) - Math.Max(0f, mvpt.ArenaRadius);

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ShouldDraw(renderer) && ray.Intersects(ref boundingSphere))
        {
            return mvpt.DrawAsPoint
                ? RenderGeometryMath.TriangleIntersection(ray, renderer?.pyramidTriangles, renderer?.pyramidVertices, world)
                : RenderGeometryMath.TriangleIntersection(ray, renderer?.sphereTriangles, renderer?.sphereVertices, world);
        }
        return null;
    }
}

public sealed class MrkrRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter
{
    private readonly AssetMRKR mrkr;

    public MrkrRenderAdapter(AssetMRKR mrkr)
    {
        this.mrkr = mrkr ?? throw new ArgumentNullException(nameof(mrkr));
    }

    public override uint AssetID => mrkr.assetID;
    public override object TargetAsset => mrkr;
    public override bool IsSelected => mrkr.isSelected;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        Vector3 position = new Vector3(mrkr.PositionX, mrkr.PositionY, mrkr.PositionZ);
        world = Matrix.RotationX(MathUtil.PiOverTwo) * Matrix.Translation(position + new Vector3(0f, 0.5f, 0f));
        boundingBox = RenderGeometryMath.CreateBoundingBox(renderer?.pyramidVertices, world);
    }

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawWidget(renderer, mrkr.isSelected, mrkr.isInvisible, IsAssetHidden(renderer, AssetType.Marker), GetDistanceFrom, ref boundingBox);

    public override void Draw(SharpRenderer renderer) => renderer.DrawPyramid(world, mrkr.isSelected, 1f);
    public override bool SpecialBlendMode(SharpRenderer renderer) => true;
    public override float GetDistanceFrom(Vector3 position) =>
        Vector3.Distance(position, new Vector3(mrkr.PositionX, mrkr.PositionY, mrkr.PositionZ));

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ShouldDraw(renderer) && ray.Intersects(ref boundingBox))
            return RenderGeometryMath.TriangleIntersection(ray, renderer?.pyramidTriangles, renderer?.pyramidVertices, world);
        return null;
    }
}

public sealed class ZlinRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter
{
    private readonly AssetZLIN zlin;

    public ZlinRenderAdapter(AssetZLIN zlin)
    {
        this.zlin = zlin ?? throw new ArgumentNullException(nameof(zlin));
    }

    public override uint AssetID => zlin.assetID;
    public override object TargetAsset => zlin;
    public override bool IsSelected => zlin.isSelected;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        world = Matrix.Translation(new Vector3(zlin.PositionX, zlin.PositionY, zlin.PositionZ));
        boundingBox = RenderGeometryMath.CreateBoundingBox(renderer?.cubeVertices, world, 0.5f);
    }

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawWidget(renderer, zlin.isSelected, zlin.isInvisible, IsAssetHidden(renderer, zlin.assetType), GetDistanceFrom, ref boundingBox);

    public override void Draw(SharpRenderer renderer) => renderer.DrawCube(world, zlin.isSelected);
    public override bool SpecialBlendMode(SharpRenderer renderer) => true;
    public override float GetDistanceFrom(Vector3 position) =>
        Vector3.Distance(position, new Vector3(zlin.PositionX, zlin.PositionY, zlin.PositionZ));

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ShouldDraw(renderer) && ray.Intersects(ref boundingBox))
            return RenderGeometryMath.TriangleIntersection(ray, renderer?.cubeTriangles, renderer?.cubeVertices, world);
        return null;
    }
}

public sealed class VoluRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter
{
    private readonly AssetVOLU volu;

    public VoluRenderAdapter(AssetVOLU volu)
    {
        this.volu = volu ?? throw new ArgumentNullException(nameof(volu));
    }

    public override uint AssetID => volu.assetID;
    public override object TargetAsset => volu;
    public override bool IsSelected => volu.isSelected;
    public override bool IsWidget => true;

    public override void CalculateTransformation(SharpRenderer renderer) => volu.VolumeShape.CalculateTransformation(renderer);

    public override bool ShouldDraw(SharpRenderer renderer) =>
        volu.VolumeShape.ShouldDraw(renderer, volu.isSelected, IsAssetHidden(renderer, AssetType.Volume), volu.isInvisible);

    public override void Draw(SharpRenderer renderer) => volu.VolumeShape.Draw(renderer, volu.isSelected);
    public override bool SpecialBlendMode(SharpRenderer renderer) => true;
    public override float GetDistanceFrom(Vector3 position) => volu.VolumeShape.GetDistanceFrom(position);

    public override float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward)
    {
        BoundingBox box = volu.VolumeShape.GetBoundingBox();
        return ComputeBoundingBoxOrFallbackCameraDepth(in box, cameraPosition, cameraForward, GetDistanceFrom(cameraPosition));
    }

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray) =>
        ShouldDraw(renderer) ? volu.VolumeShape.GetIntersectionPosition(renderer, ray) : null;

    public override BoundingBox GetBoundingBox() => volu.VolumeShape.GetBoundingBox();
}

public sealed class SfxRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter
{
    private readonly AssetSFX sfx;
    private BoundingSphere boundingSphere;
    private BoundingSphere boundingSphere2;

    public SfxRenderAdapter(AssetSFX sfx)
    {
        this.sfx = sfx ?? throw new ArgumentNullException(nameof(sfx));
    }

    public override uint AssetID => sfx.assetID;
    public override object TargetAsset => sfx;
    public override bool IsSelected => sfx.isSelected;
    public override bool IsWidget => true;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        if (sfx.PlayIn3D)
        {
            var position = (sfx.UseAttach && sfx.GetAttach?.Invoke(sfx.Attach) is IPositionableAsset ipa)
                ? new Vector3(ipa.PositionX, ipa.PositionY, ipa.PositionZ)
                : new Vector3(sfx.PositionX, sfx.PositionY, sfx.PositionZ);

            world = Matrix.Scaling(sfx.InnerRadius * 2f) * Matrix.Translation(position);
            boundingSphere = new BoundingSphere(position, sfx.InnerRadius);
            boundingSphere2 = new BoundingSphere(position, sfx.OuterRadius);
            boundingBox = BoundingBox.FromSphere(boundingSphere);
        }
        else
        {
            world = Matrix.Identity;
            boundingSphere = new BoundingSphere();
            boundingSphere2 = new BoundingSphere();
            boundingBox = new BoundingBox();
        }
    }

    public override bool ShouldDraw(SharpRenderer renderer)
    {
        if (sfx.isSelected)
            return true;
        if (IsAssetHidden(renderer, AssetType.SoundFX))
            return false;
        if (sfx.isInvisible || !sfx.PlayIn3D)
            return false;

        return ShouldDrawSphereWidget(renderer, false, false, false, GetDistanceFrom, ref boundingSphere);
    }

    public override void Draw(SharpRenderer renderer)
    {
        renderer.DrawSphere(boundingSphere, sfx.isSelected, renderer.sfxColor);
        if (sfx.isSelected && sfx.game != GameVersion.N100F)
            renderer.DrawSphere(boundingSphere2, false, renderer.sfxColor);
    }

    public override bool SpecialBlendMode(SharpRenderer renderer) => true;
    public override float GetDistanceFrom(Vector3 position) =>
        Vector3.Distance(position, new Vector3(sfx.PositionX, sfx.PositionY, sfx.PositionZ)) - sfx.InnerRadius;

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ShouldDraw(renderer) && ray.Intersects(ref boundingSphere))
            return RenderGeometryMath.TriangleIntersection(ray, renderer?.sphereTriangles, renderer?.sphereVertices, world);
        return null;
    }
}

public sealed class LiteRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter
{
    private readonly AssetLITE lite;

    public LiteRenderAdapter(AssetLITE lite)
    {
        this.lite = lite ?? throw new ArgumentNullException(nameof(lite));
    }

    public override uint AssetID => lite.assetID;
    public override object TargetAsset => lite;
    public override bool IsSelected => lite.isSelected;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        world = Matrix.Translation(new Vector3(lite.PositionX, lite.PositionY, lite.PositionZ));
        boundingBox = RenderGeometryMath.CreateBoundingBox(renderer?.cubeVertices, world, 0.5f);
    }

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawWidget(renderer, lite.isSelected, lite.isInvisible, IsAssetHidden(renderer, AssetType.Light), GetDistanceFrom, ref boundingBox);

    public override void Draw(SharpRenderer renderer) => renderer.DrawCube(world, lite.isSelected);
    public override bool SpecialBlendMode(SharpRenderer renderer) => true;
    public override float GetDistanceFrom(Vector3 position) =>
        Vector3.Distance(position, new Vector3(lite.PositionX, lite.PositionY, lite.PositionZ));

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ShouldDraw(renderer) && ray.Intersects(ref boundingBox))
            return RenderGeometryMath.TriangleIntersection(ray, renderer?.cubeTriangles, renderer?.cubeVertices, world);
        return null;
    }
}

public sealed class SdfxRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter
{
    private readonly AssetSDFX sdfx;
    private BoundingSphere boundingSphere;
    private BoundingSphere outerBoundingSphere;
    private float innerRadius = 1f;
    private float outerRadius = 1f;

    public SdfxRenderAdapter(AssetSDFX sdfx)
    {
        this.sdfx = sdfx ?? throw new ArgumentNullException(nameof(sdfx));
    }

    public override uint AssetID => sdfx.assetID;
    public override object TargetAsset => sdfx;
    public override bool IsSelected => sdfx.isSelected;
    public override bool IsWidget => true;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        Vector3 position = new Vector3(sdfx.PositionX, sdfx.PositionY, sdfx.PositionZ);
        var soundGroup = sdfx.GetSGRP?.Invoke(sdfx.SoundGroup);
        innerRadius = soundGroup == null ? 1f : (float)soundGroup.InnerRadius;
        outerRadius = soundGroup == null ? 1f : (float)soundGroup.OuterRadius;
        world = Matrix.Scaling(innerRadius * 2f) * Matrix.Translation(position);
        boundingSphere = new BoundingSphere(position, innerRadius);
        outerBoundingSphere = new BoundingSphere(position, outerRadius);
        boundingBox = BoundingBox.FromSphere(boundingSphere);
    }

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawSphereWidget(renderer, sdfx.isSelected, sdfx.isInvisible, IsAssetHidden(renderer, AssetType.SoundEffect), GetDistanceFrom, ref boundingSphere);

    public override void Draw(SharpRenderer renderer)
    {
        renderer.DrawSphere(boundingSphere, sdfx.isSelected, renderer.sfxColor);
        if (sdfx.isSelected)
            renderer.DrawSphere(outerBoundingSphere, false, renderer.sfxColor);
    }

    public override bool SpecialBlendMode(SharpRenderer renderer) => true;
    public override float GetDistanceFrom(Vector3 position) =>
        Vector3.Distance(position, new Vector3(sdfx.PositionX, sdfx.PositionY, sdfx.PositionZ)) - innerRadius;

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ShouldDraw(renderer) && ray.Intersects(ref boundingSphere))
            return RenderGeometryMath.TriangleIntersection(ray, renderer?.sphereTriangles, renderer?.sphereVertices, world);
        return null;
    }
}
