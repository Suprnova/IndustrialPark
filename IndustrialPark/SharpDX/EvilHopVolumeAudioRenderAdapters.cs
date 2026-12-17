using EvilHop.Assets;
using IndustrialPark.Archives;
using SharpDX;
using System;

namespace IndustrialPark;

public sealed class EvilHopVoluRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter
{
    private readonly AssetHost host;
    private readonly VolumeAsset volu;
    private BoundingSphere boundingSphere;

    public EvilHopVoluRenderAdapter(AssetHost host, VolumeAsset volu)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.volu = volu ?? throw new ArgumentNullException(nameof(volu));
    }

    public override uint AssetID => host.AssetID;
    public override object TargetAsset => host;
    public override bool IsSelected => host.IsSelected;
    public override bool IsWidget => true;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        switch (volu.Shape)
        {
            case VolumeAsset.Bound.Sphere sphere:
            {
                var center = new Vector3(sphere.Center.X, sphere.Center.Y, sphere.Center.Z);
                world = Matrix.Scaling(sphere.Radius * 2f) * Matrix.Translation(center);
                boundingSphere = new BoundingSphere(center, sphere.Radius);
                boundingBox = BoundingBox.FromSphere(boundingSphere);
                break;
            }
            case VolumeAsset.Bound.Cylinder cylinder:
            {
                var center = new Vector3(cylinder.Center.X, cylinder.Center.Y, cylinder.Center.Z);
                world = Matrix.Scaling(cylinder.Radius * 2f, cylinder.Height * 2f, cylinder.Radius * 2f) * Matrix.Translation(center);
                boundingBox = RenderGeometryMath.CreateBoundingBox(renderer?.cylinderVertices, world);
                boundingSphere = BoundingSphere.FromBox(boundingBox);
                break;
            }
            case VolumeAsset.Bound.Box box:
            {
                var lower = new Vector3(box.Lower.X, box.Lower.Y, box.Lower.Z);
                var upper = new Vector3(box.Upper.X, box.Upper.Y, box.Upper.Z);
                var min = Vector3.Min(lower, upper);
                var max = Vector3.Max(lower, upper);
                Vector3 size = max - min;
                Vector3 mid = (min + max) * 0.5f;
                world = Matrix.Scaling(size) * Matrix.Translation(mid);
                boundingBox = new BoundingBox(min, max);
                boundingSphere = BoundingSphere.FromBox(boundingBox);
                break;
            }
            default:
                world = Matrix.Identity;
                boundingBox = new BoundingBox();
                boundingSphere = new BoundingSphere();
                break;
        }
    }

    public override bool ShouldDraw(SharpRenderer renderer) =>
        volu.Shape is VolumeAsset.Bound.Sphere
            ? ShouldDrawSphereWidget(renderer, host.IsSelected, host.IsInvisible, IsAssetHidden(renderer, host), GetDistanceFrom, ref boundingSphere)
            : ShouldDrawWidget(renderer, host.IsSelected, host.IsInvisible, IsAssetHidden(renderer, host), GetDistanceFrom, ref boundingBox);

    public override void Draw(SharpRenderer renderer)
    {
        switch (volu.Shape)
        {
            case VolumeAsset.Bound.Sphere:
                renderer.DrawSphere(boundingSphere, host.IsSelected, renderer.trigColor);
                break;
            case VolumeAsset.Bound.Cylinder:
                renderer.DrawCylinder(world, host.IsSelected, renderer.trigColor);
                break;
            default:
                renderer.DrawCube(world, host.IsSelected, 1f);
                break;
        }
    }

    public override bool SpecialBlendMode(SharpRenderer renderer) => true;

    public override float GetDistanceFrom(Vector3 position)
    {
        if (volu.Shape is VolumeAsset.Bound.Sphere)
            return Vector3.Distance(position, boundingSphere.Center) - boundingSphere.Radius;

        return Vector3.Distance(position, boundingBox.Center);
    }

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (!ShouldDraw(renderer))
            return null;

        return volu.Shape switch
        {
            VolumeAsset.Bound.Sphere when ray.Intersects(ref boundingSphere) =>
                RenderGeometryMath.TriangleIntersection(ray, renderer?.sphereTriangles, renderer?.sphereVertices, world),
            VolumeAsset.Bound.Cylinder when ray.Intersects(ref boundingBox) =>
                RenderGeometryMath.TriangleIntersection(ray, renderer?.cylinderTriangles, renderer?.cylinderVertices, world),
            VolumeAsset.Bound.Box when ray.Intersects(ref boundingBox) =>
                RenderGeometryMath.TriangleIntersection(ray, renderer?.cubeTriangles, renderer?.cubeVertices, world),
            _ => null
        };
    }
}

public sealed class EvilHopSfxRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter
{
    private readonly AssetHost host;
    private readonly SoundFXAsset sfx;
    private BoundingSphere boundingSphere;
    private BoundingSphere boundingSphere2;

    public EvilHopSfxRenderAdapter(AssetHost host, SoundFXAsset sfx)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.sfx = sfx ?? throw new ArgumentNullException(nameof(sfx));
    }

    public override uint AssetID => host.AssetID;
    public override object TargetAsset => host;
    public override bool IsSelected => host.IsSelected;
    public override bool IsWidget => true;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        if (sfx.Positional)
        {
            Vector3 position = sfx.PlayFromEntity &&
                EvilHopHostLookups.TryGetAttachPosition(host, sfx.AttachId.Value, out var attachedPos)
                ? new Vector3(attachedPos.X, attachedPos.Y, attachedPos.Z)
                : new Vector3(sfx.Position.X, sfx.Position.Y, sfx.Position.Z);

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
        if (host.IsSelected)
            return true;
        if (IsAssetHidden(renderer, host))
            return false;
        if (host.IsInvisible || !sfx.Positional)
            return false;

        return ShouldDrawSphereWidget(renderer, false, false, false, GetDistanceFrom, ref boundingSphere);
    }

    public override void Draw(SharpRenderer renderer)
    {
        renderer.DrawSphere(boundingSphere, host.IsSelected, renderer.sfxColor);
        if (host.IsSelected && host.Game != GameVersion.N100F)
            renderer.DrawSphere(boundingSphere2, false, renderer.sfxColor);
    }

    public override bool SpecialBlendMode(SharpRenderer renderer) => true;
    public override float GetDistanceFrom(Vector3 position) =>
        Vector3.Distance(position, new Vector3(sfx.Position.X, sfx.Position.Y, sfx.Position.Z)) - sfx.InnerRadius;

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ShouldDraw(renderer) && ray.Intersects(ref boundingSphere))
            return RenderGeometryMath.TriangleIntersection(ray, renderer?.sphereTriangles, renderer?.sphereVertices, world);
        return null;
    }
}

public sealed class EvilHopSdfxRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter
{
    private readonly AssetHost host;
    private readonly SoundEffectAsset sdfx;
    private BoundingSphere boundingSphere;
    private BoundingSphere outerBoundingSphere;
    private float innerRadius = 1f;
    private float outerRadius = 1f;

    public EvilHopSdfxRenderAdapter(AssetHost host, SoundEffectAsset sdfx)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.sdfx = sdfx ?? throw new ArgumentNullException(nameof(sdfx));
    }

    public override uint AssetID => host.AssetID;
    public override object TargetAsset => host;
    public override bool IsSelected => host.IsSelected;
    public override bool IsWidget => true;

    private (float InnerRadius, float OuterRadius) ResolveRadii() =>
        EvilHopHostLookups.TryGetSoundGroupRadii(host, sdfx.SoundGroupId.Value, out float inner, out float outer)
            ? (inner, outer)
            : (1f, 1f);

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        var position = new Vector3(sdfx.Position.X, sdfx.Position.Y, sdfx.Position.Z);
        (innerRadius, outerRadius) = ResolveRadii();
        world = Matrix.Scaling(innerRadius * 2f) * Matrix.Translation(position);
        boundingSphere = new BoundingSphere(position, innerRadius);
        outerBoundingSphere = new BoundingSphere(position, outerRadius);
        boundingBox = BoundingBox.FromSphere(boundingSphere);
    }

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawSphereWidget(renderer, host.IsSelected, host.IsInvisible, IsAssetHidden(renderer, host), GetDistanceFrom, ref boundingSphere);

    public override void Draw(SharpRenderer renderer)
    {
        renderer.DrawSphere(boundingSphere, host.IsSelected, renderer.sfxColor);
        if (host.IsSelected)
            renderer.DrawSphere(outerBoundingSphere, false, renderer.sfxColor);
    }

    public override bool SpecialBlendMode(SharpRenderer renderer) => true;
    public override float GetDistanceFrom(Vector3 position) =>
        Vector3.Distance(position, new Vector3(sdfx.Position.X, sdfx.Position.Y, sdfx.Position.Z)) - innerRadius;

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ShouldDraw(renderer) && ray.Intersects(ref boundingSphere))
            return RenderGeometryMath.TriangleIntersection(ray, renderer?.sphereTriangles, renderer?.sphereVertices, world);
        return null;
    }
}

public sealed class EvilHopDupcRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter
{
    private readonly AssetHost host;
    private readonly DuplicatorAsset dupc;

    public EvilHopDupcRenderAdapter(AssetHost host, DuplicatorAsset dupc)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.dupc = dupc ?? throw new ArgumentNullException(nameof(dupc));
    }

    public override uint AssetID => host.AssetID;
    public override object TargetAsset => host;
    public override bool IsSelected => host.IsSelected;

    private uint ModelAssetId => dupc.Template.Physical.ModelId.Value;
    private Vector3 PositionVector => new(dupc.Template.Position.X, dupc.Template.Position.Y, dupc.Template.Position.Z);
    private Vector3 ScaleVector => new(dupc.Template.Scale.X, dupc.Template.Scale.Y, dupc.Template.Scale.Z);
    private Vector4 ColorVector => new(
        dupc.Template.ColorMultiplier.R,
        dupc.Template.ColorMultiplier.G,
        dupc.Template.ColorMultiplier.B,
        dupc.Template.ColorMultiplier.A);

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        world = EntityRenderAdapterHelpers.ComputeEntityWorld(
            renderer,
            ModelAssetId,
            ScaleVector,
            dupc.Template.Angle.X,
            dupc.Template.Angle.Y,
            dupc.Template.Angle.Z,
            PositionVector);

        boundingBox = EntityRenderAdapterHelpers.CreateEntityBoundingBox(renderer, ModelAssetId, world);
    }

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawEntity(
            renderer,
            host.IsSelected,
            host.IsInvisible,
            IsAssetHidden(renderer, host),
            movementPreview: false,
            ModelAssetId,
            GetDistanceFrom,
            ref boundingBox);

    public override void Draw(SharpRenderer renderer) =>
        EntityRenderAdapterHelpers.DrawModelOrCube(
            renderer,
            ModelAssetId,
            world,
            ColorVector,
            Vector3.Zero,
            host.IsSelected);

    public override bool SpecialBlendMode(SharpRenderer renderer) =>
        EntityRenderAdapterHelpers.HasSpecialBlendMode(renderer, ModelAssetId);

    public override float GetDistanceFrom(Vector3 position) =>
        BoundingBoxMath.DistanceToBoundingBoxOrOrigin(position, in boundingBox, PositionVector);

    public override float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward) =>
        ComputeBoundingBoxCameraDepth(in boundingBox, cameraPosition, cameraForward);

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray) =>
        EntityRenderAdapterHelpers.RaycastModelOrCube(
            renderer,
            ray,
            ModelAssetId,
            world,
            ref boundingBox,
            ShouldDraw(renderer));
}
