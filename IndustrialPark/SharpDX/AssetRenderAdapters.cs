using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;

namespace IndustrialPark;

public interface IAssetRenderAdapter
{
    uint AssetID { get; }
    object TargetAsset { get; }
    bool IsSelected { get; }
    bool IsJsp { get; }
    bool IsWidget { get; }
    bool IsUI { get; }
    float UiSortZ { get; }
    Matrix World { get; }

    void CalculateTransformation(SharpRenderer renderer);
    bool ShouldDraw(SharpRenderer renderer);
    void Draw(SharpRenderer renderer);
    bool SpecialBlendMode(SharpRenderer renderer);
    float GetDistanceFrom(Vector3 position);
    float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward);
    void UpdateMovementPreview(double frames);
    void ResetMovementPreview();
}

public interface IAssetPickAdapter
{
    uint AssetID { get; }
    object TargetAsset { get; }
    bool IsSelected { get; }
    bool IsUIAsset { get; }

    float? GetIntersectionPosition(SharpRenderer renderer, Ray ray);
    BoundingBox GetBoundingBox();
}

public interface IModelResourceAdapter
{
    uint AssetID { get; }
    object TargetAsset { get; }
    string FileNameWithoutExtension { get; }
    Matrix TransformMatrix { get; }

    void Draw(SharpRenderer renderer, Matrix worldViewProjection, Vector4 color, Vector3 uvAnimOffset, bool isSelected);
    RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA);
    bool SpecialBlendMode(SharpRenderer renderer);
    void ApplyScale(Vector3 factor);
}

public interface IAssetAdapterFactory
{
    IAssetRenderAdapter CreateRenderAdapter(Asset asset, AssetRenderer assetRenderer, IArchiveContext archiveContext);
    IAssetPickAdapter CreatePickAdapter(Asset asset, IAssetRenderAdapter renderAdapter);
    IModelResourceAdapter CreateModelAdapter(Asset asset);
    Action<SharpRenderer> CreateSetupAction(Asset asset);
}

public sealed class LegacyRenderableAssetAdapter : IAssetRenderAdapter, IAssetPickAdapter
{
    public IRenderableAsset Renderable { get; }
    private readonly IClickableAsset clickable;
    private readonly Asset asset;

    public LegacyRenderableAssetAdapter(IRenderableAsset renderable)
    {
        Renderable = renderable ?? throw new ArgumentNullException(nameof(renderable));
        clickable = renderable as IClickableAsset;
        asset = renderable as Asset;
    }

    public uint AssetID => Renderable.assetID;
    public object TargetAsset => Renderable;
    public bool IsSelected => asset?.isSelected ?? clickable?.isSelected ?? false;
    public bool IsJsp => Renderable is AssetJSP;
    public bool IsWidget => Renderable is AssetVOLU or AssetSFX or AssetSDFX or DynaEffectLight or DynaEffectScreenWarp or AssetMVPT { DrawAsPoint: false };
    public bool IsUI => false;
    public float UiSortZ => 0f;
    public bool IsUIAsset => asset != null && asset.assetType is AssetType.UI or AssetType.UIFont;
    public Matrix World => Renderable switch
    {
        DynaGObjectRing ring => ring.world,
        DynaEnemy enemy => enemy.world,
        _ => Matrix.Identity
    };

    public bool IsClickable => clickable != null;

    public void CalculateTransformation(SharpRenderer renderer) => Renderable.CalculateTransformation(renderer);
    public bool ShouldDraw(SharpRenderer renderer) => Renderable.ShouldDraw(renderer);
    public void Draw(SharpRenderer renderer) => Renderable.Draw(renderer);
    public bool SpecialBlendMode(SharpRenderer renderer) => Renderable.SpecialBlendMode(renderer);
    public float GetDistanceFrom(Vector3 position) => Renderable.GetDistanceFrom(position);

    public float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward)
    {
        if (clickable != null)
        {
            BoundingBox box = clickable.GetBoundingBox();
            if (box.Minimum != box.Maximum)
            {
                Vector3 center = (box.Minimum + box.Maximum) * 0.5f;
                return Vector3.Dot(center - cameraPosition, cameraForward);
            }
        }

        return Renderable.GetDistanceFrom(cameraPosition);
    }

    public void UpdateMovementPreview(double frames) { }
    public void ResetMovementPreview()
    {
        if (Renderable is DynaGObjectRing ring)
            ring.Reset();
    }

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray) =>
        Renderable.GetIntersectionPosition(renderer, ray);

    public BoundingBox GetBoundingBox() =>
        clickable != null ? clickable.GetBoundingBox() : default;
}

public sealed class LegacyModelResourceAdapter : IModelResourceAdapter
{
    public IAssetWithModel ModelAsset { get; }

    public LegacyModelResourceAdapter(IAssetWithModel modelAsset)
    {
        ModelAsset = modelAsset ?? throw new ArgumentNullException(nameof(modelAsset));
    }

    public uint AssetID => ModelAsset.assetID;
    public object TargetAsset => ModelAsset;
    public string FileNameWithoutExtension => ModelAsset.fileNameWithoutExtension;
    public Matrix TransformMatrix => ModelAsset.TransformMatrix;

    public void Draw(SharpRenderer renderer, Matrix worldViewProjection, Vector4 color, Vector3 uvAnimOffset, bool isSelected) =>
        ModelAsset.Draw(renderer, worldViewProjection, color, uvAnimOffset, isSelected);

    public RenderWareModelFile GetRenderWareModelFile(AssetRenderer rendererA) =>
        ModelAsset.GetRenderWareModelFile(rendererA);

    public bool SpecialBlendMode(SharpRenderer renderer) =>
        ModelAsset.SpecialBlendMode(renderer);

    public void ApplyScale(Vector3 factor) =>
        ModelAsset.ApplyScale(factor);
}

public sealed class DefaultAssetAdapterFactory : IAssetAdapterFactory
{
    public static DefaultAssetAdapterFactory Instance { get; } = new();

    public IAssetRenderAdapter CreateRenderAdapter(Asset asset, AssetRenderer assetRenderer, IArchiveContext archiveContext)
    {
        if (asset == null)
            return null;

        if (asset is EntityAsset entity)
            return EntityRenderAdapter.Create(entity, assetRenderer, archiveContext);

        if (asset is AssetDUPC dupc)
            return new DupcRenderAdapter(dupc, assetRenderer, archiveContext);

        if (asset is IRenderableAsset renderable)
            return new LegacyRenderableAssetAdapter(renderable);

        return null;
    }

    public IAssetPickAdapter CreatePickAdapter(Asset asset, IAssetRenderAdapter renderAdapter)
    {
        if (renderAdapter is EntityRenderAdapter entityAdapter)
            return entityAdapter;

        if (renderAdapter is DupcRenderAdapter dupcAdapter)
            return dupcAdapter;

        if (renderAdapter is LegacyRenderableAssetAdapter legacy && legacy.IsClickable)
            return legacy;

        return null;
    }

    public IModelResourceAdapter CreateModelAdapter(Asset asset)
    {
        if (asset is IAssetWithModel withModel)
            return new LegacyModelResourceAdapter(withModel);

        return null;
    }

    public Action<SharpRenderer> CreateSetupAction(Asset asset)
    {
        if (asset is ISetupableAsset setupable)
            return setupable.Setup;

        return null;
    }
}
