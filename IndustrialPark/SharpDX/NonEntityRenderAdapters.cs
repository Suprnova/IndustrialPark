using IndustrialPark.Assets;
using RenderWareFile;
using SharpDX;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;
using System.Threading;
using Buffer = SharpDX.Direct3D11.Buffer;
using Color = SharpDX.Color;

namespace IndustrialPark;

public sealed class JspRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter, IGpuResourceOwner, ISetupableAdapter, ITrackedGpuResourceOwner
{
    private readonly AssetJSP jsp;
    private GpuResourceRegistry gpuResources;
    private RenderWareModelFile registeredModel;
    private GpuResourceRegistry cachedModelRegistry;
    private int cachedModelVersion = -1;
    private RenderWareModelFile cachedModel;
    private AssetRenderer cachedNodeInfoRenderer;
    private int cachedNodeInfoVersion = -1;
    private xJSPNodeInfo[] cachedNodeInfos;

    public JspRenderAdapter(AssetJSP jsp, GpuResourceRegistry gpuResources = null)
    {
        this.jsp = jsp ?? throw new ArgumentNullException(nameof(jsp));
        this.gpuResources = gpuResources;
    }

    public AssetJSP JspAsset => jsp;
    public override uint AssetID => jsp.assetID;
    public override object TargetAsset => jsp;
    public override bool IsSelected => jsp.isSelected;
    public override bool IsJsp => true;

    public void Setup(SharpRenderer renderer)
    {
        if (renderer == null)
            return;

        gpuResources = renderer.GpuResources ?? gpuResources;
        byte[] currentData = jsp.Data;
        RWSection[] sections = jsp.ModelAsRWSections;
        if (renderer.device == null)
        {
            jsp.SetupAtomicFlagsForRender(sections, currentData, 0);
            return;
        }

        RenderWareModelFile modelFile = null;
        try
        {
            modelFile = new RenderWareModelFile(renderer.device, sections, renderer.TextureProvider, renderer.completeMeshList);
            jsp.SetNativeDataFlag(modelFile.isNativeData);
            jsp.SetupAtomicFlagsForRender(sections, currentData, modelFile.meshList?.Count ?? 0);
            renderer.GpuResources.SetModel(jsp.assetID, modelFile);
            Volatile.Write(ref registeredModel, modelFile);
        }
        catch
        {
            modelFile?.Dispose();
            ReleaseOwnedGpuResources();
            throw;
        }
    }

    internal void TrackCurrentModelIfUnset(GpuResourceRegistry fallbackRegistry = null)
    {
        gpuResources ??= fallbackRegistry;
        if (Volatile.Read(ref registeredModel) == null)
            Volatile.Write(ref registeredModel, gpuResources?.PeekModel(jsp.assetID));
    }

    void ITrackedGpuResourceOwner.TrackCurrentGpuResourceIfUnset(GpuResourceRegistry fallbackRegistry) =>
        TrackCurrentModelIfUnset(fallbackRegistry);

    void ITrackedGpuResourceOwner.ReleaseOwnedGpuResources() => ReleaseOwnedGpuResources();

    internal void ReleaseOwnedGpuResources()
    {
        cachedModel = null;
        cachedModelRegistry = null;
        cachedModelVersion = -1;
        var ownedModel = Interlocked.Exchange(ref registeredModel, null);
        if (ownedModel != null)
            gpuResources?.ReleaseModelIfMatches(jsp.assetID, ownedModel);
    }

    public void ReleaseGpuResources()
    {
        cachedModel = null;
        cachedModelRegistry = null;
        cachedModelVersion = -1;
        Volatile.Write(ref registeredModel, null);
        gpuResources?.ReleaseModel(jsp.assetID);
    }

    internal RenderWareModelFile ResolveModel(GpuResourceRegistry registry)
    {
        if (registry == null)
            return null;

        int version = registry.ModelVersion;
        if (ReferenceEquals(cachedModelRegistry, registry) && cachedModelVersion == version)
            return cachedModel;

        cachedModel = registry.GetModel(jsp.assetID);
        cachedModelRegistry = registry;
        cachedModelVersion = version;
        return cachedModel;
    }

    internal xJSPNodeInfo[] ResolveNodeInfos(AssetRenderer assetRenderer)
    {
        if (assetRenderer == null)
            return null;

        int version = assetRenderer.JspNodeInfosVersion;
        if (ReferenceEquals(cachedNodeInfoRenderer, assetRenderer) && cachedNodeInfoVersion == version)
            return cachedNodeInfos;

        cachedNodeInfos = assetRenderer.GetFromJspNodeInfos(jsp.assetID);
        cachedNodeInfoRenderer = assetRenderer;
        cachedNodeInfoVersion = version;
        return cachedNodeInfos;
    }

    public void RebuildGpuResources(SharpRenderer renderer)
    {
        Setup(renderer);
        CalculateTransformation(renderer);
    }

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        var model = ResolveModel(renderer?.GpuResources);
        if (model != null)
            boundingBox = model.ComputeBoundingBox();
    }

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawWithFrustum(renderer, jsp.isSelected, jsp.isInvisible, IsAssetHidden(renderer, jsp.assetType), ref boundingBox);

    public override void Draw(SharpRenderer renderer)
    {
        var model = ResolveModel(renderer?.GpuResources);
        xJSPNodeInfo[] nodeInfos = ResolveNodeInfos(renderer?.Assets);
        model?.RenderJsp(renderer, Matrix.Identity, jsp.isSelected, jsp.DontDrawMeshNumber, nodeInfos);
    }

    public void DrawNode(SharpRenderer renderer, RenderWareModelFile model, int atomicIndex, xJSPNodeInfo[] nodeInfos)
    {
        model?.RenderJsp(renderer, Matrix.Identity, jsp.isSelected, jsp.DontDrawMeshNumber, nodeInfos, atomicIndex);
    }

    internal void DrawNodeInPass(
        SharpRenderer renderer,
        RenderWareModelFile model,
        int atomicIndex,
        xJSPNodeInfo[] nodeInfos,
        ref RenderWareModelFile.JspPassState passState)
    {
        model?.RenderJspAtomicInPass(renderer, jsp.isSelected, jsp.DontDrawMeshNumber, nodeInfos, atomicIndex, ref passState);
    }

    public void DrawNode(SharpRenderer renderer, int atomicIndex, xJSPNodeInfo[] nodeInfos)
    {
        DrawNode(renderer, ResolveModel(renderer?.GpuResources), atomicIndex, nodeInfos);
    }

    public RenderWareModelFile GetRenderWareModelFile(AssetRenderer assetRenderer) =>
        ResolveModel(assetRenderer?.GpuResources);

    public override float GetDistanceFrom(Vector3 position) => 0f;
    public override float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward) => 0f;

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        var model = ResolveModel(renderer?.GpuResources);
        if (!ShouldDraw(renderer) || model == null)
            return null;

        return AssetJSP.RaycastAtomics(ray, ref boundingBox, model.vertexListG, model.triangleList, model.atomicBounds);
    }
}

public sealed class CamRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter
{
    private readonly AssetCAM cam;

    public CamRenderAdapter(AssetCAM cam)
    {
        this.cam = cam ?? throw new ArgumentNullException(nameof(cam));
    }

    public override uint AssetID => cam.assetID;
    public override object TargetAsset => cam;
    public override bool IsSelected => cam.isSelected;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        world = EntityRenderAdapterHelpers.ComputeCameraWidgetWorld(
            new Vector3(cam.NormalizedLeftX, cam.NormalizedLeftY, cam.NormalizedLeftZ),
            new Vector3(cam.NormalizedUpX, cam.NormalizedUpY, cam.NormalizedUpZ),
            new Vector3(cam.NormalizedForwardX, cam.NormalizedForwardY, cam.NormalizedForwardZ),
            new Vector3(cam.PositionX, cam.PositionY, cam.PositionZ));

        boundingBox = RenderGeometryMath.CreateBoundingBox(renderer?.pyramidVertices, world);
    }

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawCameraWidget(
            renderer,
            cam.isSelected,
            cam.isInvisible,
            IsAssetHidden(renderer, AssetType.Camera),
            ref boundingBox,
            AssetCAM.CameraWidgetDrawMinDistance);

    public override void Draw(SharpRenderer renderer)
    {
        renderer.DrawPyramid(world, cam.isSelected, 1f, renderer.colors.camColor);
        var camBuffer = renderer.GpuResources?.GetSharedBuffer(GpuResourceRegistry.CameraLineBufferKey);
        if (camBuffer != null)
            renderer.DrawSpline(camBuffer, 2, world, cam.isSelected ? Vector4.One : renderer.colors.camColor, true);
    }

    public override bool SpecialBlendMode(SharpRenderer renderer) => true;
    public override float GetDistanceFrom(Vector3 position) => Vector3.Distance(position, new Vector3(cam.PositionX, cam.PositionY, cam.PositionZ));

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ShouldDraw(renderer) && ray.Intersects(ref boundingBox))
            return RenderGeometryMath.TriangleIntersection(ray, renderer?.pyramidTriangles, renderer?.pyramidVertices, world);
        return null;
    }
}

