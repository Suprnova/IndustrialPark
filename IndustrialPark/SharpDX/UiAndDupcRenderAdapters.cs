using IndustrialPark.Assets;
using SharpDX;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;
using System.Drawing;

namespace IndustrialPark;

public sealed class UiEntityRenderAdapter : EntityRenderAdapter, IGpuResourceOwner
{
    private readonly AssetUI ui;
#if DEBUG
    private ShaderResourceView image;
    private string text;
#endif

    public UiEntityRenderAdapter(AssetUI entity, AssetRenderer assetRenderer = null, IArchiveContext archiveContext = null)
        : base(entity, assetRenderer, archiveContext)
    {
        ui = entity;
    }

    public override bool IsUI => true;
    public override float UiSortZ => ui.PositionZ;
    public override bool IsUIAsset => true;

    private bool IsModelUi => ui is not AssetUIFT && ui.Texture == 0;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        world = EntityRenderAdapterHelpers.ComputeUiWorld(
            renderer,
            ui.Model,
            IsModelUi,
            ui.ScaleVector,
            ui.Width,
            ui.Height,
            ui.YawRadians,
            ui.PitchRadians,
            ui.RollRadians,
            ui.PositionVector);

        CreateBoundingBox(renderer);
    }

    protected override void CreateBoundingBox(SharpRenderer renderer)
    {
        if (IsModelUi)
            base.CreateBoundingBox(renderer);
        else
        {
            boundingBox = EntityRenderAdapterHelpers.CreateEntityBoundingBox(renderer, 0, world, renderer?.planeVertices, fallbackScale: 1f);
            localBoundingBox = default;
        }
    }

    public override void Draw(SharpRenderer renderer)
    {
#if DEBUG
        if (ui is AssetUIFT uift)
        {
            bool found = false;
            var context = ResolveArchiveContext();
            if (EntityRenderAdapterHelpers.TryResolveText(context, uift.Text, out var newText))
            {
                found = true;
                if (newText != text || image == null || image.IsDisposed)
                {
                    text = newText;
                    Utilities.Dispose(ref image);
                    image = TextureRenderer.CreateTextureFromBitmap(renderer.device.Device, DrawBitmapFromText(uift, text));
                }
            }
            if (!found)
            {
                Utilities.Dispose(ref image);
                text = null;
            }

            renderer.DrawPlaneText(world, uift.isSelected, UvAnimOffset, image);
            return;
        }
#endif
        if (IsModelUi)
            base.Draw(renderer);
        else
            renderer.DrawPlane(world, ui.isSelected, ui.Texture, UvAnimOffset);
    }

#if DEBUG
    private static Bitmap DrawBitmapFromText(AssetUIFT uift, string text)
    {
        var bmp = new Bitmap(uift.Width == 0 ? 1 : uift.Width, uift.Height == 0 ? 1 : uift.Height);
        using var g = Graphics.FromImage(bmp);
        using var font = new Font("Arial", 16);
        using var brush = new SolidBrush(System.Drawing.Color.White);
        g.DrawString(text ?? "", font, brush, new PointF(0, 0));
        return bmp;
    }
#endif

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawUi(renderer, ui.isSelected, ui.isInvisible, IsAssetHidden(renderer, ui), ref boundingBox);

    public override bool SpecialBlendMode(SharpRenderer renderer) => true;

    public override float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (IsModelUi)
            return base.GetIntersectionPosition(renderer, ray);

        if (ShouldDraw(renderer) && ray.Intersects(ref boundingBox))
            return RenderGeometryMath.TriangleIntersection(ray, renderer?.planeTriangles, renderer?.planeVertices, world);
        return null;
    }

    internal override float? GetIntersectionPositionAfterBoxCheck(SharpRenderer renderer, Ray ray)
    {
        if (IsModelUi)
            return base.GetIntersectionPositionAfterBoxCheck(renderer, ray);

        if (ShouldDraw(renderer))
            return RenderGeometryMath.TriangleIntersection(ray, renderer?.planeTriangles, renderer?.planeVertices, world);
        return null;
    }

    public void ReleaseGpuResources()
    {
#if DEBUG
        Utilities.Dispose(ref image);
        text = null;
#endif
    }

    public void RebuildGpuResources(SharpRenderer renderer)
    {
#if DEBUG
        // Clear cached text so the debug UIFT texture is recreated lazily on the new device.
        Utilities.Dispose(ref image);
        text = null;
#endif
    }
}

public sealed class DupcRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter
{
    private readonly AssetDUPC dupc;
    private readonly VilEntityRenderAdapter inner;

    public DupcRenderAdapter(AssetDUPC dupc, AssetRenderer assetRenderer = null, IArchiveContext archiveContext = null)
    {
        this.dupc = dupc ?? throw new ArgumentNullException(nameof(dupc));
        inner = new VilEntityRenderAdapter(dupc.NPC, assetRenderer, archiveContext);
    }

    public override uint AssetID => dupc.assetID;
    public override object TargetAsset => dupc;
    public override bool IsSelected => dupc.isSelected;
    public override Matrix World => inner.World;

    internal override void CollectReferencedModelIds(AssetRenderer renderer, List<uint> modelIds) =>
        inner.CollectReferencedModelIds(renderer, modelIds);

    public override void CalculateTransformation(SharpRenderer renderer) => inner.CalculateTransformation(renderer);

    private void SyncNpcFlags()
    {
        dupc.NPC.isInvisible = dupc.isInvisible;
        dupc.NPC.isSelected = dupc.isSelected;
    }

    public override bool ShouldDraw(SharpRenderer renderer)
    {
        SyncNpcFlags();
        return inner.ShouldDraw(renderer);
    }

    public override void Draw(SharpRenderer renderer)
    {
        SyncNpcFlags();
        inner.Draw(renderer);
    }

    public override bool SpecialBlendMode(SharpRenderer renderer) => inner.SpecialBlendMode(renderer);
    internal override ulong GetDrawPasses(SharpRenderer renderer) => inner.GetDrawPasses(renderer);
    public override float GetDistanceFrom(Vector3 position) => inner.GetDistanceFrom(position);
    public override float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward) => inner.GetCameraDepth(cameraPosition, cameraForward);
    public override void UpdateMovementPreview(double frames) => inner.UpdateMovementPreview(frames);
    public override void ResetMovementPreview() => inner.ResetMovementPreview();
    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        SyncNpcFlags();
        return inner.GetIntersectionPosition(renderer, ray);
    }
    public override BoundingBox GetBoundingBox() => inner.GetBoundingBox();
    public override BoundingBox GetPickingBoundingBox(SharpRenderer renderer) => inner.GetPickingBoundingBox(renderer);
}
