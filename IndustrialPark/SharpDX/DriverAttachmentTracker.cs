using IndustrialPark.Assets;
using SharpDX;
using System.Collections.Generic;

namespace IndustrialPark;

/// <summary>
/// Shared versioned driver-adapter cache, cycle-guarded traversal helper, and driven
/// <c>LocalWorld</c> composer used by legacy and EvilHop entity and ring render adapters.
/// </summary>
internal sealed class DriverAttachmentTracker
{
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

        var driverRef = driver.Value;
        var activeAssetRenderer = renderer?.Assets ?? defaultAssetRenderer;
        if (activeAssetRenderer == null && !allowFallbackAdapter)
            return null;

        int version = activeAssetRenderer?.RenderAdaptersVersion ?? 0;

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

    public bool TryComputeDrivenLocalWorld(
        uint ownerAssetId,
        SharpRenderer renderer,
        HashSet<uint> visited,
        in Matrix localTransform,
        Vector3 entityPosition,
        out Matrix drivenWorld)
    {
        drivenWorld = Matrix.Identity;
        if (!TryBeginDriverTraversal(ownerAssetId, ref visited, out bool ownsVisited, out bool addedSelf))
            return false;

        try
        {
            var driverAdapter = ResolveAdapter(renderer);
            if (driverAdapter == null)
                return false;

            drivenWorld = localTransform
                * Matrix.Translation(entityPosition - driver.Value.Position)
                * (useRotation ? driverAdapter.PlatLocalRotation() : Matrix.Identity)
                * Matrix.Translation(Vector3.TransformCoordinate(Vector3.Zero, driverAdapter.LocalWorld(renderer, visited)));
            return true;
        }
        finally
        {
            EndDriverTraversal(ownerAssetId, visited, ownsVisited, addedSelf);
        }
    }
}
