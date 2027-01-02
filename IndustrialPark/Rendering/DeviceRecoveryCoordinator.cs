using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace IndustrialPark.Rendering;

/// <summary>
/// Coordinates the ordered release of all GPU resources, in-place D3D11 device recreation,
/// and ordered rebuild of renderer resources and <see cref="IGpuResourceOwner"/> instances.
/// </summary>
public static class DeviceRecoveryCoordinator
{
    public static bool TryRecover(
        SharpRenderer renderer,
        IEnumerable<IGpuResourceOwner> releaseOwners,
        Action releaseShaders,
        Action releaseDefaultTextures,
        Action releaseWidgetMeshes,
        Action releaseTrackedBuffers,
        Action recreateDevice,
        Action rebuildDefaultTextures,
        Action rebuildShaders,
        Action rebuildWidgetMeshes,
        IGpuResourceOwner textureOwner,
        IGpuResourceOwner assetOwner,
        IEnumerable<IGpuResourceOwner> additionalRebuildOwners = null)
    {
        ArgumentNullException.ThrowIfNull(recreateDevice);

        // 1. Release all GPU resources tied to the lost device before recreating it.
        var released = new HashSet<IGpuResourceOwner>(ReferenceEqualityComparer.Instance);
        if (releaseOwners != null)
        {
            foreach (var owner in releaseOwners)
            {
                if (owner != null && released.Add(owner))
                    SafeInvoke(owner.ReleaseGpuResources);
            }
        }

        if (textureOwner != null && released.Add(textureOwner))
            SafeInvoke(textureOwner.ReleaseGpuResources);

        if (assetOwner != null && released.Add(assetOwner))
            SafeInvoke(assetOwner.ReleaseGpuResources);

        if (additionalRebuildOwners != null)
        {
            foreach (var owner in additionalRebuildOwners)
            {
                if (owner != null && released.Add(owner))
                    SafeInvoke(owner.ReleaseGpuResources);
            }
        }

        SafeInvoke(releaseShaders);
        SafeInvoke(releaseDefaultTextures);
        SafeInvoke(releaseWidgetMeshes);
        SafeInvoke(releaseTrackedBuffers);

        // 2. Recreate the D3D11 device, swap chain, render targets, and state caches in place.
        try
        {
            recreateDevice();
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"D3D11 device recreation failed: {ex.Message}");
            return false;
        }

        // 3. Rebuild renderer resources and IGpuResourceOwner instances in strict dependency order.
        var rollbackActions = new List<Action>();
        try
        {
            if (rebuildDefaultTextures != null)
            {
                if (releaseDefaultTextures != null)
                    rollbackActions.Add(releaseDefaultTextures);
                rebuildDefaultTextures();
            }

            if (rebuildShaders != null)
            {
                if (releaseShaders != null)
                    rollbackActions.Add(releaseShaders);
                rebuildShaders();
            }

            if (rebuildWidgetMeshes != null)
            {
                if (releaseWidgetMeshes != null)
                    rollbackActions.Add(releaseWidgetMeshes);
                rebuildWidgetMeshes();
            }

            var rebuilt = new HashSet<IGpuResourceOwner>(ReferenceEqualityComparer.Instance);
            if (textureOwner != null && rebuilt.Add(textureOwner))
            {
                rollbackActions.Add(textureOwner.ReleaseGpuResources);
                textureOwner.RebuildGpuResources(renderer);
            }

            if (assetOwner != null && rebuilt.Add(assetOwner))
            {
                rollbackActions.Add(assetOwner.ReleaseGpuResources);
                assetOwner.RebuildGpuResources(renderer);
            }

            if (additionalRebuildOwners != null)
            {
                foreach (var owner in additionalRebuildOwners)
                {
                    if (owner != null && rebuilt.Add(owner))
                    {
                        rollbackActions.Add(owner.ReleaseGpuResources);
                        owner.RebuildGpuResources(renderer);
                    }
                }
            }

            return true;
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"D3D11 resource rebuild failed after device recreation: {ex.Message}");
            for (int i = rollbackActions.Count - 1; i >= 0; i--)
                SafeInvoke(rollbackActions[i]);
            return false;
        }
    }

    private static void SafeInvoke(Action action)
    {
        if (action == null)
            return;

        try
        {
            action();
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"Ignoring exception during GPU resource release: {ex.Message}");
        }
    }
}
