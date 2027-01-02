using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;

namespace IndustrialPark.Rendering;

/// <summary>
/// Shared versioned driver-adapter cache, cycle-guarded traversal helper, and driven
/// <c>LocalWorld</c> composer used by legacy and EvilHop entity and ring render adapters.
/// </summary>
internal sealed class DriverAttachmentTracker
{
    [ThreadStatic]
    private static bool s_cycleBrokenInTraversal;

    private readonly AssetRenderer defaultAssetRenderer;
    private readonly IArchiveContext archiveContext;
    private readonly bool allowFallbackAdapter;

    private DriverEntityReference? driver;
    private bool useRotation;
    private AssetRenderer cachedRenderer;
    private int cachedRendererVersion = -1;
    private uint cachedDriverAssetId;
    private IDriverEntityRenderAdapter cachedAdapter;

    public DriverAttachmentTracker(
        AssetRenderer defaultAssetRenderer = null,
        IArchiveContext archiveContext = null,
        bool allowFallbackAdapter = true)
    {
        this.defaultAssetRenderer = defaultAssetRenderer;
        this.archiveContext = archiveContext;
        this.allowFallbackAdapter = allowFallbackAdapter;
    }

    public DriverEntityReference? Driver => driver;
    public bool UseRotation => useRotation;
    public bool HasDriver => driver.HasValue;

    public AssetRenderer ResolveActiveAssetRenderer(SharpRenderer renderer) =>
        renderer?.Assets ?? defaultAssetRenderer;

    public void SetDriver(DriverEntityReference? driver, bool useRotation)
    {
        this.driver = driver;
        this.useRotation = useRotation;
        InvalidateCache();
    }

    public void Clear()
    {
        driver = null;
        useRotation = false;
        InvalidateCache();
    }

    public void InvalidateCache()
    {
        cachedDriverAssetId = 0;
        cachedRenderer = null;
        cachedRendererVersion = -1;
        cachedAdapter = null;
    }

    public IDriverEntityRenderAdapter ResolveAdapter(SharpRenderer renderer)
    {
        if (!driver.HasValue)
            return null;

        var activeAssetRenderer = renderer?.Assets ?? defaultAssetRenderer;
        if (activeAssetRenderer == null && !allowFallbackAdapter)
            return null;

        int version = activeAssetRenderer?.RenderAdaptersVersion ?? 0;
        return ResolveAdapter(activeAssetRenderer, version);
    }

    public IDriverEntityRenderAdapter ResolveAdapter(AssetRenderer activeAssetRenderer, int version)
    {
        if (!driver.HasValue)
            return null;

        var driverRef = driver.Value;
        if (activeAssetRenderer == null && !allowFallbackAdapter)
            return null;

        if (cachedDriverAssetId == driverRef.AssetID &&
            ReferenceEquals(cachedRenderer, activeAssetRenderer) &&
            cachedRendererVersion == version &&
            (!allowFallbackAdapter || cachedAdapter != null))
        {
            return cachedAdapter;
        }

        IDriverEntityRenderAdapter resolved = activeAssetRenderer != null &&
            activeAssetRenderer.TryGetRenderAdapter(driverRef.AssetID, out var adapter) &&
            adapter is IDriverEntityRenderAdapter driverAdapter
            ? driverAdapter
            : (allowFallbackAdapter ? driverRef.CreateFallbackAdapter(activeAssetRenderer, archiveContext) : null);

        cachedDriverAssetId = driverRef.AssetID;
        cachedRenderer = activeAssetRenderer;
        cachedRendererVersion = version;
        cachedAdapter = resolved;
        return resolved;
    }

    public bool TryBeginDriverTraversal(
        uint ownerAssetId,
        ref HashSet<uint> visited,
        out bool ownsVisited,
        out bool addedSelf)
    {
        ownsVisited = false;
        addedSelf = false;
        if (!driver.HasValue)
            return false;

        if (visited == null)
        {
            visited = EntityRenderAdapterHelpers.RentDriverVisited();
            ownsVisited = true;
        }

        addedSelf = visited.Add(ownerAssetId);
        if (visited.Contains(driver.Value.AssetID))
        {
            s_cycleBrokenInTraversal = true;
            EndDriverTraversal(ownerAssetId, visited, ownsVisited, addedSelf);
            ownsVisited = false;
            addedSelf = false;
            return false;
        }

        return true;
    }

    public static void EndDriverTraversal(
        uint ownerAssetId,
        HashSet<uint> visited,
        bool ownsVisited,
        bool addedSelf)
    {
        if (visited == null)
            return;

        if (ownsVisited)
            EntityRenderAdapterHelpers.ReturnDriverVisited(visited);
        else if (addedSelf)
            visited.Remove(ownerAssetId);
    }

    public bool IsDriverTransformCacheValid(
        uint ownerAssetId,
        SharpRenderer renderer,
        HashSet<uint> visited,
        IDriverEntityRenderAdapter driverAdapter)
    {
        if (driverAdapter == null)
            return true;

        // Fast path: 1-hop leaf driver at root traversal cannot form a cycle unless self-driven;
        // still validate the driver itself (e.g. skybox platforms, pickups) without renting a HashSet.
        if (visited == null && ownerAssetId != driverAdapter.AssetID && !driverAdapter.HasDriver)
            return driverAdapter.IsTransformCacheValid(renderer, null);

        bool ownsVisited = false;
        if (visited == null)
        {
            visited = EntityRenderAdapterHelpers.RentDriverVisited();
            ownsVisited = true;
        }

        bool addedSelf = visited.Add(ownerAssetId);
        if (visited.Contains(driverAdapter.AssetID))
        {
            EndDriverTraversal(ownerAssetId, visited, ownsVisited, addedSelf);
            return false;
        }

        try
        {
            return driverAdapter.IsTransformCacheValid(renderer, visited);
        }
        finally
        {
            EndDriverTraversal(ownerAssetId, visited, ownsVisited, addedSelf);
        }
    }

    public bool TryComputeDrivenLocalWorld(
        uint ownerAssetId,
        SharpRenderer renderer,
        HashSet<uint> visited,
        in Matrix localTransform,
        Vector3 entityPosition,
        out Matrix drivenWorld) =>
        TryComputeDrivenLocalWorld(
            ownerAssetId,
            renderer,
            visited,
            in localTransform,
            entityPosition,
            out drivenWorld,
            out _);

    public bool TryComputeDrivenLocalWorld(
        uint ownerAssetId,
        SharpRenderer renderer,
        HashSet<uint> visited,
        in Matrix localTransform,
        Vector3 entityPosition,
        out Matrix drivenWorld,
        out bool cycleBroken,
        IDriverEntityRenderAdapter preResolvedDriver = null)
    {
        drivenWorld = Matrix.Identity;
        cycleBroken = false;
        if (!driver.HasValue)
            return false;

        var driverRef = driver.Value;
        var driverAdapter = preResolvedDriver ?? ResolveAdapter(renderer);
        if (driverAdapter == null)
        {
            if (ownerAssetId == driverRef.AssetID || (visited != null && visited.Contains(driverRef.AssetID)))
            {
                cycleBroken = true;
                if (visited != null)
                    s_cycleBrokenInTraversal = true;
            }
            return false;
        }

        // Fast path: 1-hop leaf driver at root traversal cannot form a cycle; avoid HashSet pool rent/return.
        if (visited == null && ownerAssetId != driverRef.AssetID && !driverAdapter.HasDriver)
        {
            Matrix composed = localTransform * Matrix.Translation(entityPosition - driverRef.Position);
            if (useRotation)
                composed *= driverAdapter.PlatLocalRotation();
            drivenWorld = composed * Matrix.Translation(Vector3.TransformCoordinate(Vector3.Zero, driverAdapter.LocalWorld(renderer, null)));
            return true;
        }

        bool prevCycleBroken = s_cycleBrokenInTraversal;
        bool isRootTraversal = visited == null;
        if (isRootTraversal)
            s_cycleBrokenInTraversal = false;

        if (!TryBeginDriverTraversal(ownerAssetId, ref visited, out bool ownsVisited, out bool addedSelf))
        {
            cycleBroken = true;
            if (isRootTraversal)
                s_cycleBrokenInTraversal = prevCycleBroken;
            else
                s_cycleBrokenInTraversal = true;
            return false;
        }

        try
        {
            Matrix composed = localTransform * Matrix.Translation(entityPosition - driverRef.Position);
            if (useRotation)
                composed *= driverAdapter.PlatLocalRotation();
            drivenWorld = composed * Matrix.Translation(Vector3.TransformCoordinate(Vector3.Zero, driverAdapter.LocalWorld(renderer, visited)));
            cycleBroken = s_cycleBrokenInTraversal;
            return true;
        }
        finally
        {
            EndDriverTraversal(ownerAssetId, visited, ownsVisited, addedSelf);
            if (isRootTraversal)
                s_cycleBrokenInTraversal = prevCycleBroken;
        }
    }
}
