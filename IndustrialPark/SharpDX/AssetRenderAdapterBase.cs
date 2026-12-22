using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;

namespace IndustrialPark;

internal interface IModelDependentRenderAdapter
{
    void CollectReferencedModelIds(AssetRenderer renderer, List<uint> modelIds);
}

/// <summary>
/// Shared abstract base for legacy and EvilHop <see cref="IAssetRenderAdapter"/> implementations.
/// Centralizes default interface properties, bounding-box camera depth calculations, and common
/// visibility / frustum culling checks.
/// </summary>
public abstract class AssetRenderAdapterBase : IAssetRenderAdapter, IModelDependentRenderAdapter
{
    protected Matrix world = Matrix.Identity;
    protected BoundingBox boundingBox;
    private VersionedModelAdapterCache modelAdapterCache;

    protected IModelResourceAdapter ResolveModelAdapter(SharpRenderer renderer, uint modelId) =>
        modelAdapterCache.Resolve(renderer?.Assets, modelId);

    public abstract uint AssetID { get; }
    public abstract object TargetAsset { get; }
    public abstract bool IsSelected { get; }

    public virtual bool IsJsp => false;
    public virtual bool IsWidget => false;
    public virtual bool IsUI => false;
    public virtual int? SkyDomeOrder => null;
    public virtual float UiSortZ => 0f;
    public virtual bool IsUIAsset => false;
    public virtual Matrix World => world;

    public abstract void CalculateTransformation(SharpRenderer renderer);
    public abstract bool ShouldDraw(SharpRenderer renderer);
    public abstract void Draw(SharpRenderer renderer);

    public virtual bool SpecialBlendMode(SharpRenderer renderer) => false;

    internal virtual ulong GetDrawPasses(SharpRenderer renderer) => 0;

    ulong IAssetRenderAdapter.GetDrawPasses(SharpRenderer renderer) => GetDrawPasses(renderer);

    private protected ulong GetModelDrawPasses(SharpRenderer renderer, uint modelId) =>
        ResolveModelAdapter(renderer, modelId)?.GetDrawPasses(renderer) ?? 0;

    private protected bool IsLastDrawPass(SharpRenderer renderer) =>
        renderer.ActiveDrawPass is not int pass || GetDrawPasses(renderer) >> pass == 1;

    public abstract float GetDistanceFrom(Vector3 position);

    public virtual float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward) =>
        ComputeBoundingBoxOrFallbackCameraDepth(in boundingBox, cameraPosition, cameraForward, GetDistanceFrom(cameraPosition));

    public virtual void UpdateMovementPreview(double frames) { }
    public virtual void ResetMovementPreview() { }

    internal virtual void CollectReferencedModelIds(AssetRenderer renderer, List<uint> modelIds) { }

    void IModelDependentRenderAdapter.CollectReferencedModelIds(AssetRenderer renderer, List<uint> modelIds) =>
        CollectReferencedModelIds(renderer, modelIds);

    protected static void AddReferencedModelId(List<uint> modelIds, uint modelId)
    {
        if (modelId != 0)
            modelIds.Add(modelId);
    }

    public virtual bool TryGetExportableModel(AssetRenderer renderer, out uint modelAssetId, out string assetName, out Matrix exportWorld)
    {
        modelAssetId = 0;
        assetName = null;
        exportWorld = Matrix.Identity;
        return false;
    }

    public virtual BoundingBox GetBoundingBox() => boundingBox;

    public virtual BoundingBox GetPickingBoundingBox(SharpRenderer renderer) => GetBoundingBox();

    public static float ComputeBoundingBoxCameraDepth(in BoundingBox box, Vector3 cameraPosition, Vector3 cameraForward)
    {
        Vector3 center = (box.Minimum + box.Maximum) * 0.5f;
        return Vector3.Dot(center - cameraPosition, cameraForward);
    }

    public static float ComputeBoundingBoxOrFallbackCameraDepth(
        in BoundingBox box,
        Vector3 cameraPosition,
        Vector3 cameraForward,
        float fallbackDistance)
    {
        if (box.Minimum != box.Maximum)
            return ComputeBoundingBoxCameraDepth(in box, cameraPosition, cameraForward);

        return fallbackDistance;
    }

    public static bool IsAssetHidden(SharpRenderer renderer, AssetType assetType) =>
        renderer?.Visibility?.IsHidden(assetType) ?? false;

    public static bool IsAssetHidden(SharpRenderer renderer, EntityAsset entity) =>
        renderer?.Visibility?.IsHidden(entity) ?? AssetVisibilityState.Default.IsHidden(entity);

    public static bool IsAssetHidden(SharpRenderer renderer, AssetHost host) =>
        renderer?.Visibility?.IsHidden(host) ?? AssetVisibilityState.Default.IsHidden(host);

    public static bool ShouldDrawWithFrustum(
        SharpRenderer renderer,
        bool isSelected,
        bool isInvisible,
        bool isHidden,
        ref BoundingBox box)
    {
        if (isSelected)
            return true;
        if (isHidden)
            return false;
        if (isInvisible)
            return false;

        return renderer.frustum.Intersects(ref box);
    }

    public static bool ShouldDrawWidget(
        SharpRenderer renderer,
        bool isSelected,
        bool isInvisible,
        bool isHidden,
        Func<Vector3, float> getDistanceFrom,
        ref BoundingBox box,
        float maxDistance = SharpRenderer.DefaultLODTDistance)
    {
        if (isSelected)
            return true;
        if (isHidden)
            return false;
        if (isInvisible)
            return false;
        if ((renderer?.SceneState?.RenderBasedOnLodt ?? false) && getDistanceFrom(renderer.Camera.Position) > maxDistance)
            return false;

        return renderer.frustum.Intersects(ref box);
    }

    protected bool ShouldDrawWidget(
        SharpRenderer renderer,
        bool isSelected,
        bool isInvisible,
        bool isHidden,
        ref BoundingBox box,
        float maxDistance = SharpRenderer.DefaultLODTDistance)
    {
        if (isSelected)
            return true;
        if (isHidden)
            return false;
        if (isInvisible)
            return false;
        if ((renderer?.SceneState?.RenderBasedOnLodt ?? false) && GetDistanceFrom(renderer.Camera.Position) > maxDistance)
            return false;

        return renderer.frustum.Intersects(ref box);
    }

    public static bool ShouldDrawSphereWidget(
        SharpRenderer renderer,
        bool isSelected,
        bool isInvisible,
        bool isHidden,
        Func<Vector3, float> getDistanceFrom,
        ref BoundingSphere sphere,
        float maxDistance = SharpRenderer.DefaultLODTDistance)
    {
        if (isSelected)
            return true;
        if (isHidden)
            return false;
        if (isInvisible)
            return false;
        if ((renderer?.SceneState?.RenderBasedOnLodt ?? false) && getDistanceFrom(renderer.Camera.Position) > maxDistance)
            return false;

        return renderer.frustum.Intersects(ref sphere);
    }

    protected bool ShouldDrawSphereWidget(
        SharpRenderer renderer,
        bool isSelected,
        bool isInvisible,
        bool isHidden,
        ref BoundingSphere sphere,
        float maxDistance = SharpRenderer.DefaultLODTDistance)
    {
        if (isSelected)
            return true;
        if (isHidden)
            return false;
        if (isInvisible)
            return false;
        if ((renderer?.SceneState?.RenderBasedOnLodt ?? false) && GetDistanceFrom(renderer.Camera.Position) > maxDistance)
            return false;

        return renderer.frustum.Intersects(ref sphere);
    }

    public static bool ShouldDrawCameraWidget(
        SharpRenderer renderer,
        bool isSelected,
        bool isInvisible,
        bool isHidden,
        Func<Vector3, float> getDistanceFrom,
        ref BoundingBox box,
        float minDistance,
        float maxDistance = SharpRenderer.DefaultLODTDistance)
    {
        if (isSelected)
            return getDistanceFrom(renderer.Camera.Position) > minDistance;
        if (isHidden)
            return false;
        if (isInvisible)
            return false;
        if ((renderer?.SceneState?.RenderBasedOnLodt ?? false) && getDistanceFrom(renderer.Camera.Position) > maxDistance)
            return false;
        if (renderer.frustum.Intersects(ref box))
            return getDistanceFrom(renderer.Camera.Position) > minDistance;

        return false;
    }

    protected bool ShouldDrawCameraWidget(
        SharpRenderer renderer,
        bool isSelected,
        bool isInvisible,
        bool isHidden,
        ref BoundingBox box,
        float minDistance,
        float maxDistance = SharpRenderer.DefaultLODTDistance)
    {
        if (isSelected)
            return GetDistanceFrom(renderer.Camera.Position) > minDistance;
        if (isHidden)
            return false;
        if (isInvisible)
            return false;
        if ((renderer?.SceneState?.RenderBasedOnLodt ?? false) && GetDistanceFrom(renderer.Camera.Position) > maxDistance)
            return false;
        if (renderer.frustum.Intersects(ref box))
            return GetDistanceFrom(renderer.Camera.Position) > minDistance;

        return false;
    }

    public static bool ShouldDrawEntity(
        SharpRenderer renderer,
        bool isSelected,
        bool isInvisible,
        bool isHidden,
        bool movementPreview,
        uint modelId,
        Func<Vector3, float> getDistanceFrom,
        ref BoundingBox box)
    {
        if (isSelected)
            return true;
        if (isHidden)
            return false;
        if (isInvisible)
            return false;
        if (movementPreview)
            return true;

        var sceneState = renderer?.SceneState;
        if (sceneState != null && sceneState.RenderBasedOnLodt && getDistanceFrom(renderer.Camera.Position) > sceneState.GetMaxDistance(modelId))
            return false;

        return renderer.frustum.Intersects(ref box);
    }

    protected bool ShouldDrawEntity(
        SharpRenderer renderer,
        bool isSelected,
        bool isInvisible,
        bool isHidden,
        bool movementPreview,
        uint modelId,
        ref BoundingBox box)
    {
        if (isSelected)
            return true;
        if (isHidden)
            return false;
        if (isInvisible)
            return false;
        if (movementPreview)
            return true;

        var sceneState = renderer?.SceneState;
        if (sceneState != null && sceneState.RenderBasedOnLodt && GetDistanceFrom(renderer.Camera.Position) > sceneState.GetMaxDistance(modelId))
            return false;

        return renderer.frustum.Intersects(ref box);
    }

    public static bool ShouldDrawUi(
        SharpRenderer renderer,
        bool isSelected,
        bool isInvisible,
        bool isHidden,
        ref BoundingBox box)
    {
        if (isSelected)
            return true;
        if (isHidden)
            return false;
        if (isInvisible)
            return false;
        if (renderer.isDrawingUI)
            return true;

        return renderer.frustum.Intersects(ref box);
    }
}
