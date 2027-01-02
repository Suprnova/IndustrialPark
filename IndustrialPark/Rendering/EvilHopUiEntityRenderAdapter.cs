using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using SharpDX.Direct3D11;
using System.Drawing;

namespace IndustrialPark.Rendering;

public sealed class EvilHopUiEntityRenderAdapter : EvilHopEntityRenderAdapter, IGpuResourceOwner
{
    private readonly UIAsset ui;
    private readonly UIFontAsset uiFont;
#if DEBUG
    private ShaderResourceView image;
    private string text;
#endif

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
        world = EntityRenderAdapterHelpers.ComputeUiWorld(
            renderer,
            ResolveRenderModelId(renderer),
            IsModelUi,
            ScaleVector,
            Width,
            Height,
            entity.Angle.X,
            entity.Angle.Y,
            entity.Angle.Z,
            PositionVector);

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
        if (uiFont != null)
        {
            bool found = false;
            var context = ResolveArchiveContext();
            if (EntityRenderAdapterHelpers.TryResolveText(context, uiFont.TextId.Value, out var newText))
            {
                found = true;
                if (newText != text || image == null || image.IsDisposed)
                {
                    text = newText;
                    Utilities.Dispose(ref image);
                    image = TextureRenderer.CreateTextureFromBitmap(renderer.device.Device, DrawBitmapFromText(uiFont, text));
                }
            }
            if (!found)
            {
                Utilities.Dispose(ref image);
                text = null;
            }

            renderer.DrawPlaneText(world, host.IsSelected, UvAnimOffset, image);
            return;
        }
#endif
        if (IsModelUi)
            base.Draw(renderer);
        else
            renderer.DrawPlane(world, host.IsSelected, TextureId, UvAnimOffset);
    }

#if DEBUG
    private static Bitmap DrawBitmapFromText(UIFontAsset uiFont, string text)
    {
        var bmp = new Bitmap(uiFont.Width == 0 ? 1 : uiFont.Width, uiFont.Height == 0 ? 1 : uiFont.Height);
        using var g = Graphics.FromImage(bmp);
        using var font = new Font("Arial", 16);
        using var brush = new SolidBrush(System.Drawing.Color.White);
        g.DrawString(text ?? "", font, brush, new PointF(0, 0));
        return bmp;
    }
#endif

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawUi(renderer, host.IsSelected, host.IsInvisible, IsAssetHidden(renderer, host), ref boundingBox);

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
