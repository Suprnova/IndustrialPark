using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;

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

    bool TryGetExportableModel(AssetRenderer renderer, out uint modelAssetId, out string assetName, out Matrix world)
    {
        modelAssetId = 0;
        assetName = null;
        world = Matrix.Identity;
        return false;
    }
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

    void SetPipeline(IEnumerable<PipeInfo> piptEntries) { }
    void ResetPipeline() { }
    AssetMODL ResolveExportableModl(AssetRenderer renderer) => null;
}

public interface IAssetAdapterFactory
{
    IAssetRenderAdapter CreateRenderAdapter(Asset asset, AssetRenderer assetRenderer, IArchiveContext archiveContext);
    IAssetPickAdapter CreatePickAdapter(Asset asset, IAssetRenderAdapter renderAdapter);
    IModelResourceAdapter CreateModelAdapter(Asset asset);
    Action<SharpRenderer> CreateSetupAction(Asset asset);
    ISceneDescriptor CreateSceneDescriptor(Asset asset) => null;
}

public sealed class DefaultAssetAdapterFactory : IAssetAdapterFactory
{
    public static DefaultAssetAdapterFactory Instance { get; } = new();

    public IAssetRenderAdapter CreateRenderAdapter(Asset asset, AssetRenderer assetRenderer, IArchiveContext archiveContext) =>
        asset switch
        {
            null => null,
            EntityAsset entity => EntityRenderAdapter.Create(entity, assetRenderer, archiveContext),
            AssetDUPC dupc => new DupcRenderAdapter(dupc, assetRenderer, archiveContext),
            AssetJSP jsp => new JspRenderAdapter(jsp, assetRenderer?.GpuResources),
            AssetCAM cam => new CamRenderAdapter(cam),
            AssetWIRE wire => new WireRenderAdapter(wire, assetRenderer?.GpuResources),
            AssetSPLN spln => new SplnRenderAdapter(spln, assetRenderer?.GpuResources),
            AssetNGMS ngms => new NgmsRenderAdapter(ngms, assetRenderer?.GpuResources),
            AssetGRSM grsm => new GrsmRenderAdapter(grsm, assetRenderer?.GpuResources),
            AssetDTRK dtrk => new DtrkRenderAdapter(dtrk, assetRenderer?.GpuResources),
            AssetMVPT mvpt => new MvptRenderAdapter(mvpt),
            AssetMRKR mrkr => new MrkrRenderAdapter(mrkr),
            AssetZLIN zlin => new ZlinRenderAdapter(zlin),
            AssetVOLU volu => new VoluRenderAdapter(volu),
            AssetSFX sfx => new SfxRenderAdapter(sfx),
            AssetLITE lite => new LiteRenderAdapter(lite),
            AssetSDFX sdfx => new SdfxRenderAdapter(sdfx),
            DynaEnemy enemy => new DynaEnemyRenderAdapter(enemy),
            RenderableDynaBase dyna => RenderableDynaRenderAdapter.Create(dyna),
            _ => null
        };

    public IAssetPickAdapter CreatePickAdapter(Asset asset, IAssetRenderAdapter renderAdapter)
    {
        if (renderAdapter is JspRenderAdapter)
            return null;

        return renderAdapter as IAssetPickAdapter;
    }

    public IModelResourceAdapter CreateModelAdapter(Asset asset) =>
        asset switch
        {
            AssetMODL modl => new ModlModelResourceAdapter(modl),
            AssetMINF minf => new MinfModelResourceAdapter(minf),
            _ => null
        };

    public Action<SharpRenderer> CreateSetupAction(Asset asset) =>
        asset switch
        {
            AssetMODL modl => new ModlModelResourceAdapter(modl).Setup,
            AssetJSP jsp => new JspRenderAdapter(jsp).Setup,
            AssetWIRE wire => new WireRenderAdapter(wire).Setup,
            AssetSPLN spln => new SplnRenderAdapter(spln).Setup,
            _ => null
        };

    public ISceneDescriptor CreateSceneDescriptor(Asset asset) =>
        SceneDescriptorFactory.Create(asset);
}
