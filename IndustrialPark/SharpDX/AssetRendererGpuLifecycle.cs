using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;

namespace IndustrialPark;

internal static class AssetRendererGpuLifecycle
{
    public static void ReleaseAll(AssetRenderer owner, IEnumerable<IModelResourceAdapter> modelAdapters)
    {
        var released = new HashSet<object>(ReferenceEqualityComparer.Instance);

        foreach (var adapter in owner.GetRenderAdaptersSnapshot())
            ReleaseTarget(adapter, released);

        foreach (var jsp in owner.GetRenderableJSPsSnapshot())
            ReleaseTarget(owner.GetJspRenderAdapter(jsp), released);

        foreach (var modelAdapter in modelAdapters)
            ReleaseTarget(modelAdapter, released);

        owner.GpuResources.DisposeAll();
    }

    public static void RebuildAll(AssetRenderer owner, IEnumerable<IModelResourceAdapter> modelAdapters, SharpRenderer renderer)
    {
        if (renderer == null)
            return;

        var rebuilt = new HashSet<object>(ReferenceEqualityComparer.Instance);

        // Rebuild model assets and JSPs first so entities referencing them see rebuilt meshes.
        foreach (var modelAdapter in modelAdapters)
            RebuildTarget(modelAdapter, renderer, rebuilt);

        foreach (var jsp in owner.GetRenderableJSPsSnapshot())
            RebuildTarget(owner.GetJspRenderAdapter(jsp), renderer, rebuilt);

        foreach (var adapter in owner.GetRenderAdaptersSnapshot())
            RebuildTarget(adapter, renderer, rebuilt);
    }

    private static void ReleaseTarget(IAssetRenderAdapter adapter, HashSet<object> released)
    {
        if (adapter == null)
            return;

        if (adapter is IGpuResourceOwner adapterOwner && released.Add(adapter))
            SafeRelease(adapterOwner.ReleaseGpuResources);

        ReleaseObject(adapter.TargetAsset, released);
    }

    private static void ReleaseTarget(IModelResourceAdapter adapter, HashSet<object> released)
    {
        if (adapter == null)
            return;

        if (adapter is IGpuResourceOwner adapterOwner && released.Add(adapter))
            SafeRelease(adapterOwner.ReleaseGpuResources);

        ReleaseObject(adapter.TargetAsset, released);
    }

    private static void ReleaseObject(object target, HashSet<object> released)
    {
        if (target == null || !released.Add(target))
            return;

        if (target is IGpuResourceOwner owner)
            SafeRelease(owner.ReleaseGpuResources);
        else if (target is IDisposableAsset disposable)
            SafeRelease(disposable.Dispose);
    }

    private static void SafeRelease(Action releaseAction)
    {
        try
        {
            releaseAction();
        }
        catch
        {
        }
    }

    private static void RebuildTarget(IAssetRenderAdapter adapter, SharpRenderer renderer, HashSet<object> rebuilt)
    {
        if (adapter == null)
            return;

        if (adapter is IGpuResourceOwner adapterOwner && rebuilt.Add(adapter))
            InvokeRebuild(() => adapterOwner.RebuildGpuResources(renderer));

        RebuildObject(adapter.TargetAsset, renderer, rebuilt);
    }

    private static void RebuildTarget(IModelResourceAdapter adapter, SharpRenderer renderer, HashSet<object> rebuilt)
    {
        if (adapter == null)
            return;

        if (adapter is IGpuResourceOwner adapterOwner && rebuilt.Add(adapter))
            InvokeRebuild(() => adapterOwner.RebuildGpuResources(renderer));

        RebuildObject(adapter.TargetAsset, renderer, rebuilt);
    }

    private static void RebuildObject(object target, SharpRenderer renderer, HashSet<object> rebuilt)
    {
        if (target == null || !rebuilt.Add(target))
            return;

        if (target is IGpuResourceOwner owner)
            InvokeRebuild(() => owner.RebuildGpuResources(renderer));
        else if (target is ISetupableAsset setupable)
            InvokeRebuild(() => setupable.Setup(renderer));
    }

    private static void InvokeRebuild(Action rebuildAction)
    {
        try
        {
            rebuildAction();
        }
        catch (SharpDXException ex) when (RenderLoopPolicy.IsDeviceLost(ex))
        {
            throw;
        }
        catch
        {
        }
    }
}
